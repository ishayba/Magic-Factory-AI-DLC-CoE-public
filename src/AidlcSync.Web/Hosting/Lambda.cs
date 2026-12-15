// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// הרצה ב-AWS Lambda. אותו קוד ואותה חבילה כמו ב-IIS; ההבדל רק בדרך ההרצה:
//   פונקציית web  – ASP.NET Core מאחורי API Gateway (AddAWSLambdaHosting). פעיל רק בתוך Lambda.
//   פונקציית jobs – AIDLC_FUNCTION=jobs. מקבלת אירועים מ-SQS (בקשות סנכרון מה-webhook)
//                   ומ-EventBridge (תזמון כל כמה דקות, וסנכרון לילי), ומריצה את אותו SyncProcessor.
// מצב הרכיבים (health) נשמר באחסון בסוף כל הרצה של jobs, ונקרא ב-web, כי לכל מופע זיכרון משלו.
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.Lambda.Core;
using Amazon.Lambda.RuntimeSupport;
using Amazon.SQS;
using Amazon.SQS.Model;
using AidlcSync.Health;
using AidlcSync.Storage;
using AidlcSync.Sync;

namespace AidlcSync.Hosting;

public static class LambdaEnv
{
    /// <summary>רץ בתוך AWS Lambda (Lambda מגדיר את המשתנה הזה בכל פונקציה).</summary>
    public static bool InLambda => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AWS_LAMBDA_FUNCTION_NAME"));
    /// <summary>זו פונקציית ה-jobs (ולא ה-web).</summary>
    public static bool IsJobsFunction => InLambda && string.Equals(Environment.GetEnvironmentVariable("AIDLC_FUNCTION"), "jobs", StringComparison.OrdinalIgnoreCase);
    /// <summary>מפתח ההגדרה שבה נשמר מצב הרכיבים בין מופעים.</summary>
    public const string HealthKey = "runtime-health";
}

public static class SyncRequestJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    public static string Serialize(SyncRequest r) => JsonSerializer.Serialize(r, Options);
    public static SyncRequest? Deserialize(string s) => JsonSerializer.Deserialize<SyncRequest>(s, Options);
}

/// <summary>תור הסנכרון ב-Lambda: הודעה ל-SQS. פונקציית ה-jobs מקבלת אותה ומעבדת.</summary>
public sealed class SqsSyncQueue : ISyncQueue
{
    private readonly IAmazonSQS _sqs;
    private readonly string _url;
    public SqsSyncQueue(IAmazonSQS sqs, string queueUrl) { _sqs = sqs; _url = queueUrl; }
    public async ValueTask EnqueueAsync(SyncRequest r) =>
        await _sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = _url, MessageBody = SyncRequestJson.Serialize(r) });
    public int Pending => 0;   // לא נבדק בכל בקשה; העומק מופיע ב-CloudWatch
}

/// <summary>הפעלה של פונקציית ה-jobs: לולאת Lambda שמטפלת באירועי SQS ו-EventBridge.</summary>
public static class LambdaJobs
{
    public static async Task RunAsync(IServiceProvider services)
    {
        using var handler = HandlerWrapper.GetHandlerWrapper((Func<Stream, ILambdaContext, Task<Stream>>)((input, ctx) => HandleAsync(services, input, ctx)));
        using var bootstrap = new LambdaBootstrap(handler);
        await bootstrap.RunAsync();
    }

    /// <summary>
    /// אירוע אחד. SQS: {"Records":[{"eventSource":"aws:sqs","body":"<SyncRequest>"}]}.
    /// תזמון: {"job":"tick"} או {"job":"nightly"} (Input בכלל של EventBridge).
    /// </summary>
    public static async Task<Stream> HandleAsync(IServiceProvider services, Stream input, ILambdaContext? ctx)
    {
        var store = services.GetRequiredService<IIntentStore>();
        var health = services.GetRequiredService<HealthMonitor>();
        var processor = services.GetRequiredService<SyncProcessor>();
        var trigger = services.GetRequiredService<TriggerOptions>();
        using var cts = new CancellationTokenSource(ctx is null ? TimeSpan.FromMinutes(5) : ctx.RemainingTime - TimeSpan.FromSeconds(10));
        var ct = cts.Token;

        health.Import(await store.GetSettingsAsync(LambdaEnv.HealthKey, ct));
        var node = await JsonNode.ParseAsync(input, cancellationToken: ct);
        var handled = 0;
        if (node?["Records"] is JsonArray records)
        {
            foreach (var rec in records)
            {
                if (rec?["eventSource"]?.GetValue<string>() != "aws:sqs") continue;
                var req = SyncRequestJson.Deserialize(rec["body"]?.GetValue<string>() ?? "");
                if (req is null) continue;
                await processor.ProcessAsync(req, ct);
                handled++;
            }
        }
        else
        {
            var job = node?["job"]?.GetValue<string>() ?? "tick";
            await processor.RunOpsAsync(ct);
            if (processor.TickRequest(job == "nightly", trigger.Polling) is { } r) await processor.ProcessAsync(r, ct);
            handled++;
        }
        await store.SaveSettingsAsync(LambdaEnv.HealthKey, health.Export(), ct);

        var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"{{\"handled\":{handled}}}"));
        return ms;
    }
}
