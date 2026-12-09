// Unified Portal AI-DLC · AidlcSync
//
// לקוח REST ל-Azure DevOps Server (מקומי). קריאה בלבד: אין כאן אף קריאה שכותבת.
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using AidlcSync.Health;

namespace AidlcSync.AzureDevOps;

public sealed class AzdoOptions
{
    /// <summary>כתובת ה-Collection, למשל https://tfs.corp.local/tfs/DefaultCollection</summary>
    public string CollectionUrl { get; set; } = "";
    public List<string> Projects { get; set; } = new();
    /// <summary>Azure DevOps Server 2022 – 7.0. אם השרת שודרג, אפשר 7.1.</summary>
    public string ApiVersion { get; set; } = "7.0";
    /// <summary>"Windows" – זהות ה-Application Pool. "Pat" – AzureDevOps:Pat מהסודות.</summary>
    public string Auth { get; set; } = "Windows";
    public string? Pat { get; set; }
    /// <summary>ענפים לפי סדר עדיפות; הראשון שקיים בריפו נקרא.</summary>
    public List<string> Branches { get; set; } = new() { "main", "master" };
    /// <summary>שורש התיקייה שבה AI-DLC שומר את העבודה.</summary>
    public string RootPath { get; set; } = "/aidlc";
}

public sealed record AzdoRepo(string Id, string Name, string Project);
public sealed record AzdoItem(string Path, string ObjectId, bool IsFolder);

public sealed class AzdoClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly AzdoOptions _o;
    private readonly HealthMonitor _health;

    public AzdoClient(HttpClient http, AzdoOptions options, HealthMonitor health)
    {
        _http = http;
        _o = options;
        _health = health;
    }

    private string Url(string project, string path, string query = "") =>
        $"{_o.CollectionUrl.TrimEnd('/')}/{Uri.EscapeDataString(project)}/_apis/git/{path}?{query}{(query == "" ? "" : "&")}api-version={_o.ApiVersion}";

    private async Task<T?> GetAsync<T>(string url, CancellationToken ct)
    {
        try
        {
            using var res = await _http.GetAsync(url, ct);
            if (res.StatusCode == HttpStatusCode.NotFound) { _health.Ok("azdo"); return default; }
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)res.StatusCode} {res.ReasonPhrase}");
            await using var s = await res.Content.ReadAsStreamAsync(ct);
            var value = await JsonSerializer.DeserializeAsync<T>(s, Json, ct);
            _health.Ok("azdo");
            return value;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _health.Fail("azdo", ex.Message);
            throw;
        }
    }

    private sealed record ListOf<T>(List<T> Value);
    private sealed record RepoDto(string Id, string Name, ProjectDto Project);
    private sealed record ProjectDto(string Name);
    private sealed record RefDto(string Name, string ObjectId);
    private sealed record ItemDto(string Path, string ObjectId, [property: JsonPropertyName("isFolder")] bool IsFolder, string? Content);

    public async Task<IReadOnlyList<AzdoRepo>> ListReposAsync(string project, CancellationToken ct)
    {
        var r = await GetAsync<ListOf<RepoDto>>(Url(project, "repositories"), ct);
        return r?.Value.Select(x => new AzdoRepo(x.Id, x.Name, x.Project.Name)).ToList() ?? new List<AzdoRepo>();
    }

    /// <summary>הענף הראשון מתוך Branches שקיים בריפו, וה-commit שבראשו.</summary>
    public async Task<(string Branch, string Head)?> GetHeadAsync(AzdoRepo repo, CancellationToken ct)
    {
        foreach (var b in _o.Branches)
        {
            var r = await GetAsync<ListOf<RefDto>>(Url(repo.Project, $"repositories/{repo.Id}/refs", $"filter=heads/{Uri.EscapeDataString(b)}"), ct);
            var exact = r?.Value.FirstOrDefault(x => x.Name == $"refs/heads/{b}");
            if (exact is not null) return (b, exact.ObjectId);
        }
        return null;
    }

    /// <summary>כל הקבצים מתחת ל-RootPath ב-commit נתון. null אם התיקייה לא קיימת בריפו.</summary>
    public async Task<IReadOnlyList<AzdoItem>?> ListAidlcFilesAsync(AzdoRepo repo, string commit, CancellationToken ct)
    {
        var q = $"scopePath={Uri.EscapeDataString(_o.RootPath)}&recursionLevel=Full&versionDescriptor.version={commit}&versionDescriptor.versionType=commit";
        var r = await GetAsync<ListOf<ItemDto>>(Url(repo.Project, $"repositories/{repo.Id}/items", q), ct);
        return r?.Value.Where(i => !i.IsFolder).Select(i => new AzdoItem(i.Path, i.ObjectId, false)).ToList();
    }

    public async Task<string> GetFileAsync(AzdoRepo repo, string path, string commit, CancellationToken ct)
    {
        var q = $"path={Uri.EscapeDataString(path)}&versionDescriptor.version={commit}&versionDescriptor.versionType=commit&includeContent=true";
        var r = await GetAsync<ItemDto>(Url(repo.Project, $"repositories/{repo.Id}/items", q), ct)
                ?? throw new FileNotFoundException(path);
        return r.Content ?? "";
    }
}
