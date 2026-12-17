// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// ספק GitHub (Source:Mode = "GitHub"). קריאה בלבד, דרך ה-REST API של GitHub:
//   1. ה-commit בראש הענף           GET /repos/{repo}/commits/{branch}
//   2. כל הקבצים תחת aidlc/ ב-commit  GET /repos/{repo}/git/trees/{sha}?recursive=1
//   3. רק קבצים שה-sha שלהם השתנה     GET /repos/{repo}/git/blobs/{sha}
// אותו מבנה כמו ספק Azure DevOps: אותו פענוח, אותו אחסון, אותם intents.
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AidlcSync.Health;
using AidlcSync.Model;
using AidlcSync.Parsing;
using AidlcSync.Storage;

namespace AidlcSync.Sync;

public sealed class GitHubClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly GitHubSourceOptions _o;
    private readonly HealthMonitor _health;

    public GitHubClient(HttpClient http, SourceOptions src, HealthMonitor health)
    {
        _http = http; _o = src.GitHub; _health = health;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("aidlc-sync/1.3");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        if (!string.IsNullOrWhiteSpace(_o.Token))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _o.Token);
    }

    private string Url(string repo, string path) => $"{_o.ApiUrl.TrimEnd('/')}/repos/{repo}/{path}";

    private async Task<JsonElement?> GetAsync(string url, CancellationToken ct)
    {
        try
        {
            using var res = await _http.GetAsync(url, ct);
            if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict) { _health.Ok("azdo", "GitHub"); return null; }
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"GitHub HTTP {(int)res.StatusCode} {res.ReasonPhrase}");
            await using var s = await res.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(s, cancellationToken: ct);
            _health.Ok("azdo", "GitHub");
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _health.Fail("azdo", ex.Message);
            throw;
        }
    }

    /// <summary>הענף הראשון שקיים, וה-commit שבראשו.</summary>
    public async Task<(string Branch, string Head)?> GetHeadAsync(string repo, CancellationToken ct)
    {
        foreach (var b in _o.Branches)
        {
            var c = await GetAsync(Url(repo, $"commits/{Uri.EscapeDataString(b)}"), ct);
            if (c is { } e && e.TryGetProperty("sha", out var sha)) return (b, sha.GetString()!);
        }
        return null;
    }

    /// <summary>כל הקבצים תחת RootPath ב-commit נתון: (נתיב עם / בהתחלה, sha של הקובץ).</summary>
    public async Task<IReadOnlyList<(string Path, string Sha)>> ListAidlcFilesAsync(string repo, string commit, CancellationToken ct)
    {
        var t = await GetAsync(Url(repo, $"git/trees/{commit}?recursive=1"), ct);
        if (t is not { } tree || !tree.TryGetProperty("tree", out var items)) return Array.Empty<(string, string)>();
        var root = _o.RootPath.Trim('/') + "/";
        return items.EnumerateArray()
            .Where(i => i.GetProperty("type").GetString() == "blob")
            .Select(i => (Path: i.GetProperty("path").GetString()!, Sha: i.GetProperty("sha").GetString()!))
            .Where(i => i.Path.StartsWith(root, StringComparison.Ordinal))
            .Select(i => ("/" + i.Path, i.Sha))
            .ToList();
    }

    public async Task<string> GetBlobAsync(string repo, string sha, CancellationToken ct)
    {
        var b = await GetAsync(Url(repo, $"git/blobs/{sha}"), ct) ?? throw new FileNotFoundException(sha);
        var content = b.GetProperty("content").GetString() ?? "";
        return b.TryGetProperty("encoding", out var enc) && enc.GetString() == "base64"
            ? Encoding.UTF8.GetString(Convert.FromBase64String(content.Replace("\n", "")))
            : content;
    }

    /// <summary>
    /// אימות חתימת webhook של GitHub (X-Hub-Signature-256 = "sha256=" + HMAC-SHA256 של הגוף עם הסוד).
    /// השוואה בזמן קבוע.
    /// </summary>
    public static bool VerifySignature(ReadOnlySpan<byte> body, string? header, string? secret)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(header) || !header.StartsWith("sha256=", StringComparison.Ordinal)) return false;
        var expected = "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(header));
    }
}

public sealed class GitHubSyncService
{
    private readonly GitHubClient _gh;
    private readonly IIntentStore _store;
    private readonly OrgMap _org;
    private readonly HealthMonitor _health;
    private readonly SourceOptions _src;
    private readonly ILogger<GitHubSyncService> _log;

    public GitHubSyncService(GitHubClient gh, IIntentStore store, OrgMap org, HealthMonitor health, SourceOptions src, ILogger<GitHubSyncService> log)
    { _gh = gh; _store = store; _org = org; _health = health; _src = src; _log = log; }

    public static string KeyOf(string repo) => $"github/{repo}";
    private static string NameOf(string repo) => repo.Contains('/') ? repo[(repo.IndexOf('/') + 1)..] : repo;

    /// <summary>האם הריפו ברשימת Source:GitHub:Repos (בלי תלות באותיות גדולות).</summary>
    public bool IsConfigured(string repo) => _src.GitHub.Repos.Any(r => r.Equals(repo, StringComparison.OrdinalIgnoreCase));

    /// <returns>מספר הריפו שהשתנו.</returns>
    public async Task<int> SyncAsync(string? onlyRepo, string trigger, bool force, CancellationToken ct)
    {
        var repos = onlyRepo is null ? _src.GitHub.Repos : _src.GitHub.Repos.Where(r => r.Equals(onlyRepo, StringComparison.OrdinalIgnoreCase)).ToList();
        if (repos.Count == 0) { _health.Fail("azdo", "Source:GitHub:Repos ריק"); return 0; }
        var changed = 0;
        foreach (var repo in repos)
        {
            ct.ThrowIfCancellationRequested();
            if (await SyncRepoAsync(repo, trigger, force, ct)) changed++;
        }
        return changed;
    }

    public async Task<bool> SyncRepoAsync(string repo, string trigger, bool force, CancellationToken ct)
    {
        var key = KeyOf(repo);
        var name = NameOf(repo);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var prev = await _store.GetRepoAsync(key, ct);
        var head = await _gh.GetHeadAsync(repo, ct);
        if (head is null)
        {
            if (prev is null) return false;
            await _store.SaveRepoAsync(new(key, name, null, AidlcParser.Iso(now)!, Array.Empty<RawFile>(), Array.Empty<string>()), Array.Empty<IntentRecord>(), ct);
            return true;
        }
        if (!force && prev?.Head == head.Value.Head) return false;

        var errors = new List<string>();
        var known = prev?.Files.ToDictionary(f => f.Path) ?? new Dictionary<string, RawFile>();
        var files = new List<RawFile>();
        var fetched = 0;
        foreach (var (path, sha) in (await _gh.ListAidlcFilesAsync(repo, head.Value.Head, ct)).Where(f => AidlcPaths.IsRelevant(f.Path.TrimStart('/'))))
        {
            if (known.TryGetValue(path, out var k) && k.ObjectId == sha) { files.Add(k); continue; }
            try { files.Add(new RawFile(path, sha, await _gh.GetBlobAsync(repo, sha, ct))); fetched++; }
            catch (Exception ex) when (ex is not OperationCanceledException) { errors.Add($"{path}: {ex.Message}"); }
        }

        var intents = new List<IntentRecord>();
        foreach (var g in AidlcPaths.Group(files.Select(f => (f.Path.TrimStart('/'), f.Text))))
        {
            var id = $"{name}/{g.Space}/{g.Label}";
            try { intents.Add(AidlcParser.BuildIntent(id, name, g.Space, g.Label, g.StateMd!, g.Audits.Select(a => a.Text), now, _org.Find(id, g.Label, name))); }
            catch (Exception ex) { errors.Add($"{id}: {ex.Message}"); }
        }

        if (errors.Count > 0) _health.Fail("parser", $"{key}: {errors[0]}");
        else _health.Ok("parser", $"{intents.Count} intents ב-{key}");
        try
        {
            await _store.SaveRepoAsync(new(key, name, head.Value.Head, AidlcParser.Iso(now)!, files, intents.Select(i => i.Id).ToList()), intents, ct);
            _health.Ok("storage", $"נכתב: {key}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _health.Fail("storage", ex.Message); throw; }
        await _store.AppendLogAsync(new(AidlcParser.Iso(now)!, trigger, key, head.Value.Head, intents.Count, fetched, errors), ct);
        _log.LogInformation("Synced {Repo} at {Head}: {Intents} intents, {Fetched} fetched, {Errors} errors", key, head.Value.Head, intents.Count, fetched, errors.Count);
        return true;
    }
}
