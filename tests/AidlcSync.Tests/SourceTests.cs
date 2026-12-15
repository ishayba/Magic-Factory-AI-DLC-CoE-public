// פורטל "מפעל הקסם" AI-DLC CoE · בדיקות לספק GitHub, לחתימת webhook ולפונקציית ה-jobs של Lambda
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AidlcSync.Health;
using AidlcSync.Hosting;
using AidlcSync.Ops;
using AidlcSync.Parsing;
using AidlcSync.Storage;
using AidlcSync.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AidlcSync.Tests;

/// <summary>GitHub מדומה: מגיש את fixtures/repos/{repo} דרך ה-API של commits, trees ו-blobs.</summary>
public sealed class FakeGitHub : HttpMessageHandler
{
    private readonly Dictionary<string, string> _blobs = new();   // sha -> text
    private readonly Dictionary<string, List<(string Path, string Sha)>> _trees = new(StringComparer.OrdinalIgnoreCase);
    public int Requests;

    public FakeGitHub(string owner, params string[] repos)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures", "repos");
        foreach (var repo in repos)
        {
            var dir = Path.Combine(root, repo);
            var list = new List<(string, string)>();
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(f);
                var sha = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
                _blobs[sha] = text;
                list.Add((Path.GetRelativePath(dir, f).Replace('\\', '/'), sha));
            }
            list.Add(("README.md", "0000"));   // קובץ מחוץ ל-aidlc/ – חייב להיות מסונן
            _trees[$"{owner}/{repo}"] = list;
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Interlocked.Increment(ref Requests);
        var path = req.RequestUri!.AbsolutePath;   // /repos/{owner}/{repo}/...
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var repo = $"{parts[1]}/{parts[2]}";
        HttpResponseMessage Json(JsonNode n) => new(HttpStatusCode.OK) { Content = new StringContent(n.ToJsonString(), Encoding.UTF8, "application/json") };
        if (!_trees.TryGetValue(repo, out var tree)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (parts[3] == "commits")
            return Task.FromResult(parts[4] == "main" ? Json(new JsonObject { ["sha"] = "head-" + repo.Replace('/', '-') }) : new HttpResponseMessage(HttpStatusCode.NotFound));
        if (parts[3] == "git" && parts[4] == "trees")
            return Task.FromResult(Json(new JsonObject { ["tree"] = new JsonArray(tree.Select(t => (JsonNode)new JsonObject { ["path"] = t.Path, ["sha"] = t.Sha, ["type"] = "blob" }).ToArray()) }));
        if (parts[3] == "git" && parts[4] == "blobs")
            return Task.FromResult(Json(new JsonObject { ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(_blobs[parts[5]])), ["encoding"] = "base64" }));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

public class GitHubSourceTests
{
    private static string Fixtures => Path.Combine(AppContext.BaseDirectory, "fixtures");

    private static (ServiceProvider Sp, string StorePath, FakeGitHub Fake) Build(params string[] repos)
    {
        var storePath = Path.Combine(Path.GetTempPath(), $"aidlc-{Guid.NewGuid():N}.json");
        var fake = new FakeGitHub("acme", repos);
        var src = new SourceOptions { Mode = "GitHub", GitHub = new GitHubSourceOptions { Repos = repos.Select(r => "acme/" + r).ToList() } };
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddSingleton(src);
        s.AddSingleton(new TriggerOptions { Polling = false });
        s.AddSingleton<HealthMonitor>();
        s.AddSingleton<IIntentStore>(new JsonIntentStore(storePath));
        s.AddSingleton(new OrgMap(Path.Combine(Fixtures, "org-map.json")));
        s.AddSingleton(new NotificationOptions());
        s.AddHttpClient("notify");
        s.AddSingleton<Notifier>();
        s.AddScoped<OpsJobs>();
        s.AddSingleton(sp => new GitHubClient(new HttpClient(fake), src, sp.GetRequiredService<HealthMonitor>()));
        s.AddScoped<GitHubSyncService>();
        s.AddSingleton<SyncProcessor>();
        return (s.BuildServiceProvider(), storePath, fake);
    }

    [Fact]
    public async Task GitHub_source_produces_same_intents_as_folder()
    {
        var (sp, path, _) = Build("core-systems", "integration");
        try
        {
            await sp.GetRequiredService<SyncProcessor>().ProcessAsync(new SyncRequest("test", null), default);
            var got = (await sp.GetRequiredService<IIntentStore>().GetPortalDataAsync()).Intents.Select(i => i.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var expected = GoldenTests.ParseFixtures().Where(i => i.Repo is "core-systems" or "integration").Select(i => i.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.NotEmpty(expected);
            Assert.Equal(expected, got);
        }
        finally { await sp.DisposeAsync(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task Unchanged_head_skips_download()
    {
        var (sp, path, fake) = Build("core-systems");
        try
        {
            var p = sp.GetRequiredService<SyncProcessor>();
            await p.ProcessAsync(new SyncRequest("first", null), default);
            var after1 = fake.Requests;
            await p.ProcessAsync(new SyncRequest("second", null), default);
            Assert.Equal(1, fake.Requests - after1);   // רק בדיקת ה-commit בראש הענף
        }
        finally { await sp.DisposeAsync(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task Lambda_jobs_handles_sqs_and_schedule_events_and_saves_health()
    {
        var (sp, path, _) = Build("core-systems");
        try
        {
            var body = SyncRequestJson.Serialize(new SyncRequest("webhook", null, GitHubRepo: "acme/core-systems"));
            var sqs = new JsonObject { ["Records"] = new JsonArray(new JsonObject { ["eventSource"] = "aws:sqs", ["body"] = body }) };
            var res = await LambdaJobs.HandleAsync(sp, new MemoryStream(Encoding.UTF8.GetBytes(sqs.ToJsonString())), null);
            Assert.Contains("\"handled\":1", new StreamReader(res).ReadToEnd());
            var store = sp.GetRequiredService<IIntentStore>();
            Assert.NotEmpty((await store.GetPortalDataAsync()).Intents);
            var health = await store.GetSettingsAsync(LambdaEnv.HealthKey);
            Assert.NotNull(health?["lastSync"]);

            var tick = await LambdaJobs.HandleAsync(sp, new MemoryStream(Encoding.UTF8.GetBytes("{\"job\":\"tick\"}")), null);
            Assert.Contains("\"handled\":1", new StreamReader(tick).ReadToEnd());

            // מופע אחר (כמו פונקציית ה-web) קורא את מצב הרכיבים מהאחסון
            var other = new HealthMonitor();
            other.Import(await store.GetSettingsAsync(LambdaEnv.HealthKey));
            Assert.Equal("ok", other.Snapshot()["storage"].Status);
            Assert.NotNull(other.LastSync);
        }
        finally { await sp.DisposeAsync(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void GitHub_webhook_signature()
    {
        var body = Encoding.UTF8.GetBytes("{\"ref\":\"refs/heads/main\"}");
        const string secret = "0123456789abcdef0123456789abcdef";
        var sig = "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)).ToLowerInvariant();
        Assert.True(GitHubClient.VerifySignature(body, sig, secret));
        Assert.False(GitHubClient.VerifySignature(body, sig, secret + "x"));
        Assert.False(GitHubClient.VerifySignature(body, "sha1=abc", secret));
        Assert.False(GitHubClient.VerifySignature(body, null, secret));
        Assert.False(GitHubClient.VerifySignature(body, sig, null));
    }
}
