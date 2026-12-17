// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync – שרת הסנכרון והפורטל
//
// מגיש את הפורטל (wwwroot/index.html), מקבל Service Hook מ-Azure DevOps Server,
// ושומר את מצב כל ה-intents בקובץ JSON מאוחד או ב-MongoDB, לפי Storage:Provider.
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AidlcSync.AzureDevOps;
using AidlcSync.Health;
using AidlcSync.Hosting;
using AidlcSync.Lomda;
using AidlcSync.Ops;
using AidlcSync.Parsing;
using AidlcSync.Security;
using AidlcSync.Storage;
using AidlcSync.Sync;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Identity.Web;
using Microsoft.AspNetCore.Server.IISIntegration;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;
var root = builder.Environment.ContentRootPath;

// ---------- סביבת הרצה: IIS / Kestrel, או AWS Lambda ----------
// אותה חבילה בשני המצבים. ב-Lambda: פונקציית web (API Gateway) ופונקציית jobs (SQS + תזמון).
var inLambda = LambdaEnv.InLambda;
var jobsFunction = LambdaEnv.IsJobsFunction;
if (inLambda && !jobsFunction) builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);   // בלי Lambda – לא עושה כלום

// ---------- הגדרות ----------
var azdo = cfg.GetSection("AzureDevOps").Get<AzdoOptions>() ?? new AzdoOptions();
var trigger = cfg.GetSection("Trigger").Get<TriggerOptions>() ?? new TriggerOptions();
builder.Services.AddSingleton(azdo);
builder.Services.AddSingleton(trigger);
builder.Services.AddSingleton<HealthMonitor>();
// מקור הנתונים – פרמטר אחד, Source:Mode: "AzureDevOps" | "GitHub" | "Folder"
var source = cfg.GetSection("Source").Get<SourceOptions>() ?? new SourceOptions();
builder.Services.AddSingleton(source);
builder.Services.AddScoped<FolderSyncService>();
builder.Services.AddHttpClient<GitHubClient>(c => c.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddScoped<GitHubSyncService>();
// התראות: Teams (Workflows) ו/או מייל
builder.Services.AddSingleton(cfg.GetSection("Notifications").Get<NotificationOptions>() ?? new NotificationOptions());
builder.Services.AddHttpClient("notify", c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<Notifier>();
builder.Services.AddScoped<OpsJobs>();
builder.Services.AddSingleton(new OrgMap(Path.Combine(root, cfg["OrgMap:Path"] ?? "App_Data/org-map.json")));

// ---------- אחסון: הפרמטר היחיד שמחליפים כשמונגו מוקצה ----------
var provider = cfg["Storage:Provider"] ?? "Json";
if (inLambda && !provider.Equals("Mongo", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("ב-Lambda אין דיסק קבוע: Storage:Provider חייב להיות Mongo");
builder.Services.AddSingleton<IIntentStore>(_ => provider.Equals("Mongo", StringComparison.OrdinalIgnoreCase)
    ? new MongoIntentStore(cfg["Storage:Mongo:ConnectionString"] ?? throw new InvalidOperationException("Storage:Mongo:ConnectionString חסר"),
                           cfg["Storage:Mongo:Database"] ?? "aidlc")
    : new JsonIntentStore(Path.Combine(root, cfg["Storage:Json:Path"] ?? "App_Data/portal-data.json")));

// ---------- Azure DevOps Server ----------
builder.Services.AddHttpClient<AzdoClient>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(60);
    c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    if (azdo.Auth.Equals("Pat", StringComparison.OrdinalIgnoreCase))
    {
        var pat = cfg["AzureDevOps:Pat"] ?? throw new InvalidOperationException("AzureDevOps:Pat חסר");
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + pat)));
    }
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // Auth=Windows: זהות ה-Application Pool (חשבון שירות עם Read לקוד)
    UseDefaultCredentials = azdo.Auth.Equals("Windows", StringComparison.OrdinalIgnoreCase),
});
builder.Services.AddScoped<RepoSyncService>();
builder.Services.AddSingleton<SyncProcessor>();
if (inLambda)
{
    // מפתחות ההצפנה של העוגיות משותפים לכל המופעים (באחסון)
    builder.Services.AddDataProtection().SetApplicationName("aidlc-portal");
    builder.Services.AddSingleton<Microsoft.Extensions.Options.IConfigureOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>>(sp =>
        new Microsoft.Extensions.Options.ConfigureOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o => o.XmlRepository = new StoreXmlRepository(sp.GetRequiredService<IIntentStore>())));
    // תור הסנכרון ב-SQS; פונקציית ה-jobs מעבדת אותו (Hosting/Lambda.cs)
    var queueUrl = cfg["Sync:QueueUrl"] ?? throw new InvalidOperationException("Sync:QueueUrl חסר (כתובת ה-SQS)");
    builder.Services.AddSingleton<Amazon.SQS.IAmazonSQS>(_ => new Amazon.SQS.AmazonSQSClient());
    builder.Services.AddSingleton<ISyncQueue>(sp => new SqsSyncQueue(sp.GetRequiredService<Amazon.SQS.IAmazonSQS>(), queueUrl));
}
else
{
    // IIS / Kestrel: תור בזיכרון ועבודה ברקע באותו תהליך
    builder.Services.AddSingleton<SyncQueue>();
    builder.Services.AddSingleton<ISyncQueue>(sp => sp.GetRequiredService<SyncQueue>());
    builder.Services.AddHostedService<SyncWorker>();
}

// ---------- הרשאות ----------
// ---------- הזדהות: Security:Mode = "EntraId" | "Windows" | "Dev" (מקומי בלבד) ----------
// שלוש רמות גישה:
//   אנונימי  – צפייה בלבד, רק אם Security:AnonymousAccess = true
//   מזוהה    – צפייה. אם Security:ViewerRole מוגדר, רק מי שיש לו את התפקיד
//   מורשה    – Security:AdminRole: עריכת הנחות, סנכרון מלא, יומן
var securityMode = cfg["Security:Mode"] ?? "Windows";
var none = securityMode.Equals("None", StringComparison.OrdinalIgnoreCase);
if (inLambda && securityMode.Equals("Windows", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("ב-Lambda אין הזדהות Windows: Security:Mode חייב להיות EntraId או None");
var entra = securityMode.Equals("EntraId", StringComparison.OrdinalIgnoreCase);
var anonymous = cfg.GetValue<bool>("Security:AnonymousAccess");
var viewerRole = cfg["Security:ViewerRole"];
var adminRole = cfg["Security:AdminRole"] ?? cfg["Security:AdminGroup"];   // AdminGroup – השם הישן

var dev = securityMode.Equals("Dev", StringComparison.OrdinalIgnoreCase) && builder.Environment.IsDevelopment();
if (dev)
{
    // הרצה מקומית בלבד: כולם מזוהים כ-dev ומורשים. לא פועל מחוץ ל-Development
    DevAuthHandler.AdminRole = adminRole ?? DevAuthHandler.AdminRole;
    builder.Services.AddAuthentication(DevAuthHandler.Scheme).AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.Scheme, null);
}
else if (none)
{
    // בלי הזדהות: צפייה לפי AnonymousAccess, ניהול חסום
    builder.Services.AddAuthentication(NoAuthHandler.SchemeName).AddScheme<AuthenticationSchemeOptions, NoAuthHandler>(NoAuthHandler.SchemeName, null);
}
else if (entra)
{
    // Entra ID (OpenID Connect). ב-Entra מגדירים App Roles ומשייכים אליהם קבוצות; התפקיד מגיע בטענת "roles"
    builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
        .AddMicrosoftIdentityWebApp(cfg.GetSection("AzureAd"));
    builder.Services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, o =>
    {
        var previous = o.Events.OnRedirectToIdentityProvider;
        o.Events.OnRedirectToIdentityProvider = async ctx =>
        {
            // קריאות API לא מפנות לדף כניסה: מחזירות 401, והפורטל מציג כפתור "התחברות"
            if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/lomda/api")) { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; ctx.HandleResponse(); return; }
            if (previous is not null) await previous(ctx);
        };
    });
}
else
{
    builder.Services.AddAuthentication(IISDefaults.AuthenticationScheme);
}

builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("Viewer", p =>
    {
        if (anonymous) { p.RequireAssertion(_ => true); return; }
        p.RequireAuthenticatedUser();
        if (!string.IsNullOrWhiteSpace(viewerRole)) p.RequireAssertion(c => c.User.IsInRole(viewerRole) || (!string.IsNullOrWhiteSpace(adminRole) && c.User.IsInRole(adminRole)));
    });
    o.AddPolicy("Admin", p =>
    {
        p.RequireAuthenticatedUser();
        if (string.IsNullOrWhiteSpace(adminRole)) p.RequireAssertion(_ => false); else p.RequireRole(adminRole);
    });
    o.FallbackPolicy = o.GetPolicy("Viewer");
});

// ---------- אבטחה (ממצאי בדיקת החדירה) ----------
var secOpts = cfg.GetSection("Security").Get<SecurityOptions>() ?? new SecurityOptions();
// SEC-07: סוד ה-webhook חייב להיות ארוך מספיק, אחרת השרת לא עולה
if (trigger.Webhook && !source.IsFolder && (cfg["Webhook:Secret"]?.Length ?? 0) < 32)
    throw new InvalidOperationException("Webhook:Secret חייב להיות באורך 32 תווים לפחות (או Trigger:Webhook=false)");
// SEC-06: הגבלת קצב לנתיבים פתוחים או כבדים
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    static string Part(HttpContext c) => c.User.Identity?.Name ?? c.Connection.RemoteIpAddress?.ToString() ?? "?";
    o.AddPolicy("webhook", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "?", _ => new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("admin", c => RateLimitPartition.GetFixedWindowLimiter(Part(c), _ => new() { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("lomda", c => RateLimitPartition.GetFixedWindowLimiter(Part(c), _ => new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// פונקציית ה-jobs ב-Lambda: לא שרת web, רק לולאת אירועים (SQS + תזמון)
if (jobsFunction)
{
    await LambdaJobs.RunAsync(app.Services);
    return;
}

app.UseAidlcSecurity(secOpts, entra);
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });

var api = app.MapGroup("/api");
api.AddEndpointFilter(async (ctx, next) => { ctx.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(ctx); });

// ---------- קריאה לפורטל ----------
// מצב חי לכל רכיב, לתצוגת הארכיטקטורה בפורטל (מתעדכן כל 10 שניות)
api.MapGet("/health", async (HttpContext http, IIntentStore store, HealthMonitor health, ISyncQueue q, CancellationToken ct) =>
{
    if (inLambda) health.Import(await store.GetSettingsAsync(LambdaEnv.HealthKey, ct));   // המצב שפונקציית ה-jobs שמרה
    var isAdmin = http.User.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(adminRole) && http.User.IsInRole(adminRole);
    var components = new Dictionary<string, object>(health.Snapshot().ToDictionary(kv => kv.Key, kv => (object)kv.Value));
    components["queue"] = new { status = q.Pending > 20 ? "warn" : "ok", pending = q.Pending };
    var data = await store.GetPortalDataAsync(ct);
    var repos = await store.GetReposAsync(ct);
    var overall = components.Values.OfType<ComponentHealth>().Any(c => c.Status == "error") ? "error" : "ok";
    // SEC-08: מי שאינו מנהל רואה מצב בלבד, בלי הודעות שגיאה, שמות ריפו או הגדרות
    if (!isAdmin)
        return Results.Ok(new
        {
            status = overall, storage = store.ProviderName, version = AppVersion, now = AidlcParser.Iso(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            stats = new { lastSync = health.LastSync, repos = repos.Count, intents = data.Intents.Count },
            components = components.ToDictionary(kv => kv.Key, kv => (object)new { status = kv.Value is ComponentHealth c ? c.Status : "ok" }),
        });
    return Results.Ok(new
    {
        status = overall,
        storage = store.ProviderName,
        now = AidlcParser.Iso(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
        version = AppVersion,
        trigger,
        stats = new { lastSync = health.LastSync, repos = repos.Count, intents = data.Intents.Count },
        components,
    });
});

// מי מחובר, והאם הוא מנהל CoE
api.MapGet("/me", (HttpContext http) =>
{
    var u = http.User;
    var authenticated = u.Identity?.IsAuthenticated == true;
    var name = authenticated ? (u.FindFirst("name")?.Value ?? u.Identity!.Name) : null;
    return Results.Ok(new
    {
        user = name,
        isAuthenticated = authenticated,
        isAdmin = authenticated && !string.IsNullOrWhiteSpace(adminRole) && u.IsInRole(adminRole),
        mode = dev ? "Dev" : entra ? "EntraId" : none ? "None" : "Windows",
        anonymousAccess = anonymous,
        loginUrl = "login",
        logoutUrl = entra ? "logout" : null,
    });
}).AllowAnonymous();

// הנחות החישוב לתמונת ההנהלה: כולם קוראים, רק מנהלים כותבים (בקובץ ה-JSON או ב-Mongo)
var publicSettings = new[] { "exec", "links", "costs" };
api.MapGet("/settings/{key}", async (string key, IIntentStore store, CancellationToken ct) =>
    !publicSettings.Contains(key) ? Results.NotFound()
    : await store.GetSettingsAsync(key, ct) is { } s ? Results.Ok(s) : Results.NoContent());

// מגמה: תמונת מצב אחת ליום, נרשמת ברקע
api.MapGet("/trends", async (IIntentStore store, CancellationToken ct) =>
    Results.Ok(await store.GetSettingsAsync("trends", ct) ?? new JsonObject { ["points"] = new JsonArray() }));
api.MapGet("/portal-data", async (IIntentStore store, CancellationToken ct) => Results.Ok(await store.GetPortalDataAsync(ct)));
api.MapGet("/intents/{**id}", async (string id, IIntentStore store, CancellationToken ct) =>
    await store.GetIntentAsync(id, ct) is { } i ? Results.Ok(i) : Results.NotFound());
// הקבצים המקוריים, בנתיב שהפורטל מכיר: <repo>/aidlc/spaces/...
// SEC-09: מקובץ ה-audit יוצאות רק השורות שהפורטל צריך (אירוע, שלב, שלב-על, זמן), בלי תוכן חופשי
api.MapGet("/files", async (IIntentStore store, CancellationToken ct) =>
    Results.Ok((await store.GetReposAsync(ct)).SelectMany(r => r.Files.Select(f => new { path = $"{r.RepoName}/{f.Path.TrimStart('/')}", text = AuditFilter.Minimize(f.Path, f.Text) }))));

// ---------- Service Hook מ-Azure DevOps Server ("Code pushed") ----------
api.MapPost("/webhooks/azure-devops", async (HttpRequest req, ISyncQueue q, HealthMonitor health, ILogger<Program> log) =>
{
    if (!trigger.Webhook) return Results.NotFound();
    var expected = cfg["Webhook:Secret"];
    var got = req.Headers["X-Aidlc-Secret"].ToString();
    if (string.IsNullOrEmpty(expected) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(got), Encoding.UTF8.GetBytes(expected)))
    {
        health.Fail("webhook", "התקבלה קריאה עם סוד שגוי");
        return Results.Unauthorized();
    }

    if (req.ContentLength > 1_000_000) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    JsonDocument doc;
    try { doc = await JsonDocument.ParseAsync(req.Body); } catch (JsonException) { return Results.BadRequest(); }
    using var _doc = doc;
    var r = doc.RootElement;
    if (r.TryGetProperty("eventType", out var et) && et.GetString() != "git.push") return Results.Accepted();
    if (!r.TryGetProperty("resource", out var res) || !res.TryGetProperty("repository", out _)) return Results.BadRequest();
    var repoEl = res.GetProperty("repository");
    var repo = new AzdoRepo(repoEl.GetProperty("id").GetString()!, repoEl.GetProperty("name").GetString()!,
                            repoEl.GetProperty("project").GetProperty("name").GetString()!);
    if (!azdo.Projects.Contains(repo.Project, StringComparer.OrdinalIgnoreCase)) return Results.Accepted();
    var branches = res.TryGetProperty("refUpdates", out var ru)
        ? ru.EnumerateArray().Select(u => u.GetProperty("name").GetString() ?? "").ToList() : new List<string>();
    if (!branches.Any(b => azdo.Branches.Any(x => b == $"refs/heads/{x}"))) return Results.Accepted();

    await q.EnqueueAsync(new SyncRequest("webhook", repo));
    health.Ok("webhook", $"push ל-{repo.Project}/{repo.Name}");
    log.LogInformation("Webhook queued {Project}/{Repo}", repo.Project, repo.Name);
    return Results.Accepted();
}).AllowAnonymous().RequireRateLimiting("webhook");

// ---------- Webhook מ-GitHub ("push"), כש-Source:Mode = GitHub ----------
// GitHub חותם את הגוף ב-HMAC-SHA256 עם הסוד (X-Hub-Signature-256). אותו סוד כמו Webhook:Secret
api.MapPost("/webhooks/github", async (HttpRequest req, ISyncQueue q, HealthMonitor health, ILogger<Program> log) =>
{
    if (!trigger.Webhook || !source.IsGitHub) return Results.NotFound();
    if (req.ContentLength > 5_000_000) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms);
    if (!GitHubClient.VerifySignature(ms.ToArray(), req.Headers["X-Hub-Signature-256"].ToString(), cfg["Webhook:Secret"]))
    {
        health.Fail("webhook", "התקבלה קריאה מ-GitHub עם חתימה שגויה");
        return Results.Unauthorized();
    }
    var ev = req.Headers["X-GitHub-Event"].ToString();
    if (ev == "ping") { health.Ok("webhook", "GitHub ping"); return Results.Ok(); }
    if (ev != "push") return Results.Accepted();
    JsonDocument doc;
    try { doc = JsonDocument.Parse(ms.ToArray()); } catch (JsonException) { return Results.BadRequest(); }
    using var _doc = doc;
    var r = doc.RootElement;
    if (!r.TryGetProperty("repository", out var repoEl) || !repoEl.TryGetProperty("full_name", out var fn)) return Results.BadRequest();
    var repo = fn.GetString()!;
    var gitRef = r.TryGetProperty("ref", out var refEl) ? refEl.GetString() ?? "" : "";
    if (!source.GitHub.Repos.Any(x => x.Equals(repo, StringComparison.OrdinalIgnoreCase))) return Results.Accepted();
    if (!source.GitHub.Branches.Any(b => gitRef == $"refs/heads/{b}")) return Results.Accepted();
    await q.EnqueueAsync(new SyncRequest("webhook", null, GitHubRepo: repo));
    health.Ok("webhook", $"push ל-{repo}");
    log.LogInformation("GitHub webhook queued {Repo}", repo);
    return Results.Accepted();
}).AllowAnonymous().RequireRateLimiting("webhook");

// ---------- ניהול ----------
var admin = api.MapGroup("/admin").RequireAuthorization("Admin").RequireRateLimiting("admin");
admin.MapPost("/resync", async (ISyncQueue q) => { await q.EnqueueAsync(new SyncRequest("manual", null, Force: true)); return Results.Accepted(); });
admin.MapPut("/settings/{key}", async (string key, JsonObject body, HttpContext http, IIntentStore store, CancellationToken ct) =>
{
    static bool Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && d >= 0 && double.IsFinite(d);
    // SEC-10: טקסט חופשי נחתך ומנוקה מתווי בקרה; הפורטל מקודד אותו בהצגה
    static string? Text(JsonNode? n, int max) { if (n is not JsonValue v || !v.TryGetValue<string>(out var s)) return null; s = new string(s.Where(ch => !char.IsControl(ch)).ToArray()); return s.Length > max ? s[..max] : s; }
    static bool Url(string? u) => string.IsNullOrEmpty(u) || (u.StartsWith('/') && !u.StartsWith("//") && !u.StartsWith("/\\")) ||
        (Uri.TryCreate(u, UriKind.Absolute, out var x) && (x.Scheme == Uri.UriSchemeHttps || x.Scheme == Uri.UriSchemeHttp));
    JsonObject clean;
    switch (key)
    {
        case "exec":   // הנחות החישוב בתמונת ההנהלה
            if (!Num(body["agentHour"]) || !Num(body["delayDay"]) || !Num(body["slaHours"]) || body["base"] is not JsonObject b || b.Any(kv => !Num(kv.Value)))
                return Results.BadRequest(new { error = "agentHour, delayDay, slaHours ו-base חייבים להיות מספרים אי-שליליים" });
            clean = new JsonObject { ["agentHour"] = body["agentHour"]!.GetValue<double>(), ["delayDay"] = body["delayDay"]!.GetValue<double>(),
                                     ["slaHours"] = body["slaHours"]!.GetValue<double>(), ["base"] = b.DeepClone() };
            // ספי התובנות בתמונת ההנהלה (אופציונליים; בלעדיהם – ברירות המחדל בפורטל)
            foreach (var (name, max) in new[] { ("waitPct", 100.0), ("rejectPct", 100.0), ("slowGateHours", 24.0 * 90), ("smoothGates", 33.0) })
            {
                if (body[name] is null) continue;
                if (!Num(body[name]) || body[name]!.GetValue<double>() > max) return Results.BadRequest(new { error = $"{name} חייב להיות מספר בין 0 ל-{max}" });
                clean[name] = body[name]!.GetValue<double>();
            }
            break;
        case "links":  // הקישור ללומדה ולדוח ההסמכה שלה
            var lomda = body["lomdaUrl"]?.GetValue<string>(); var report = body["lomdaReportUrl"]?.GetValue<string>();
            if (!Url(lomda) || !Url(report)) return Results.BadRequest(new { error = "כתובת לא תקינה: https://… או נתיב שמתחיל ב-/" });
            clean = new JsonObject { ["lomdaUrl"] = lomda, ["lomdaReportUrl"] = report };
            break;
        case "costs":  // עלויות בפועל שיובאו (Anthropic Console / Admin API, AWS, Kiro)
            if (body["rows"] is not JsonArray rows || rows.Count > 5000) return Results.BadRequest(new { error = "rows חסר או גדול מ-5000" });
            var ok = new JsonArray();
            foreach (var r in rows)
            {
                var month = r?["month"]?.GetValue<string>() ?? "";
                if (!System.Text.RegularExpressions.Regex.IsMatch(month, @"^\d{4}-(0[1-9]|1[0-2])$") || !Num(r?["amountIls"]))
                    return Results.BadRequest(new { error = $"שורה לא תקינה: {r?.ToJsonString()}" });
                ok.Add(new JsonObject { ["month"] = month, ["unit"] = Text(r?["unit"], 80), ["tool"] = Text(r?["tool"], 80), ["amountIls"] = r!["amountIls"]!.GetValue<double>() });
            }
            clean = new JsonObject { ["rows"] = ok, ["source"] = Text(body["source"], 200) };
            break;
        default: return Results.NotFound();
    }
    clean["updatedAt"] = AidlcParser.Iso(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    clean["updatedBy"] = http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name;

    // היסטוריית שינויים: מי שינה, מתי, ומה היה הערך הקודם
    var old = await store.GetSettingsAsync(key, ct);
    var hist = await store.GetSettingsAsync("history-" + key, ct) ?? new JsonObject { ["items"] = new JsonArray() };
    var items = hist["items"] as JsonArray ?? new JsonArray();
    items.Insert(0, new JsonObject { ["at"] = clean["updatedAt"]!.DeepClone(), ["by"] = clean["updatedBy"]?.DeepClone(),
        ["old"] = key == "costs" ? null : old?.DeepClone(), ["new"] = key == "costs" ? new JsonObject { ["rows"] = (clean["rows"] as JsonArray)!.Count } : clean.DeepClone() });
    while (items.Count > 100) items.RemoveAt(items.Count - 1);
    hist["items"] = items.DeepClone();
    await store.SaveSettingsAsync("history-" + key, (JsonObject)hist.DeepClone(), ct);
    await store.SaveSettingsAsync(key, clean, ct);
    return Results.Ok(clean);
});
admin.MapGet("/settings/{key}/history", async (string key, IIntentStore store, CancellationToken ct) =>
    Results.Ok(await store.GetSettingsAsync("history-" + key, ct) ?? new JsonObject { ["items"] = new JsonArray() }));

// התראות: מה פתוח מעבר ליעד, והודעת בדיקה
admin.MapGet("/notifications/preview", async (OpsJobs ops, Notifier n, CancellationToken ct) =>
    Results.Ok(new { configured = n.Configured, slaHours = await ops.SlaHoursAsync(ct), overdue = await ops.OverdueAsync(ct) }));
admin.MapPost("/notifications/test", async (Notifier n, NotificationOptions o, CancellationToken ct) =>
{
    if (!n.Configured) return Results.BadRequest(new { error = "לא הוגדרו Teams או SMTP ב-Notifications" });
    await n.SendAsync("בדיקה ממפעל הקסם", "אם ההודעה הגיעה, ההתראות מוגדרות נכון.", o.CoeEmails, ct);
    return Results.Ok(new { sent = true });
});
admin.MapGet("/sync-log", async (IIntentStore store, int? take, CancellationToken ct) => Results.Ok(await store.GetLogAsync(take ?? 100, ct)));

// ---------- כניסה ויציאה ----------
app.MapGet("/login", (string? returnUrl) =>
{
    var props = new AuthenticationProperties { RedirectUri = SecurityMiddleware.SafeReturnUrl(returnUrl) };   // SEC-01
    if (dev || none) return Results.Redirect(props.RedirectUri!);
    return entra ? Results.Challenge(props, new[] { OpenIdConnectDefaults.AuthenticationScheme })
                 : Results.Challenge(props, new[] { IISDefaults.AuthenticationScheme });
}).AllowAnonymous();
if (entra)
{
    app.MapGet("/logout", () => Results.SignOut(new AuthenticationProperties { RedirectUri = "/" },
        new[] { CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme })).AllowAnonymous();
}

// ---------- הלומדה: wwwroot/lomda/index.html + /lomda/api ----------
app.MapLomda("Admin");

app.Run();

public partial class Program
{
    // גרסת השרת מ-<Version> ב-csproj, מוצגת בקטן ליד שם הפורטל
    static readonly string AppVersion = (typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .FirstOrDefault() as System.Reflection.AssemblyInformationalVersionAttribute)?.InformationalVersion.Split('+')[0] ?? "?";
}
