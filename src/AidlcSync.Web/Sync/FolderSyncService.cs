// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// מקור נתונים מתיקייה מקומית, בלי Azure DevOps (Source:Mode = "Folder").
// כל תת-תיקייה של Source:FolderPath היא ריפו. מתאים להרצה במחשב פיתוח, בהדגמה,
// או מול clone מקומי של ריפו אמיתי. ה-fixtures של הפרויקט עובדים כאן כמו שהם.
using System.Security.Cryptography;
using System.Text;
using AidlcSync.Health;
using AidlcSync.Model;
using AidlcSync.Parsing;
using AidlcSync.Storage;

namespace AidlcSync.Sync;

/// <summary>
/// "הקופסה" של מקור הנתונים: Source:Mode בוחר את הספק, ושאר המערכת לא יודעת מאיפה הגיעו הקבצים.
///   Folder      – תיקייה מקומית (נתוני דוגמה, clone מקומי)
///   AzureDevOps – Azure DevOps Server בארגון, או Azure DevOps Services בענן (הגדרות בסעיף AzureDevOps)
///   GitHub      – ריפו אחד או יותר ב-GitHub (הגדרות ב-Source:GitHub)
/// </summary>
public sealed class SourceOptions
{
    public string Mode { get; set; } = "AzureDevOps";
    public string FolderPath { get; set; } = "../../fixtures/repos";
    public GitHubSourceOptions GitHub { get; set; } = new();

    public bool IsFolder => Mode.Equals("Folder", StringComparison.OrdinalIgnoreCase);
    public bool IsGitHub => Mode.Equals("GitHub", StringComparison.OrdinalIgnoreCase);
}

public sealed class GitHubSourceOptions
{
    /// <summary>ריפו בפורמט owner/name, למשל ishayba/Magic-Factory-AI-DLC-CoE-public</summary>
    public List<string> Repos { get; set; } = new();
    /// <summary>ענפים לפי סדר עדיפות; הראשון שקיים בריפו נקרא.</summary>
    public List<string> Branches { get; set; } = new() { "main", "master" };
    /// <summary>שורש תיקיית AI-DLC בריפו.</summary>
    public string RootPath { get; set; } = "aidlc";
    /// <summary>https://api.github.com, או כתובת GitHub Enterprise Server (…/api/v3).</summary>
    public string ApiUrl { get; set; } = "https://api.github.com";
    /// <summary>אסימון קריאה (משתנה סביבה Source__GitHub__Token). בלי אסימון: ריפו ציבורי בלבד, ומגבלת קצב נמוכה.</summary>
    public string? Token { get; set; }
}

public sealed class FolderSyncService
{
    private readonly SourceOptions _o;
    private readonly IIntentStore _store;
    private readonly OrgMap _org;
    private readonly HealthMonitor _health;
    private readonly string _root;

    public FolderSyncService(SourceOptions o, IIntentStore store, OrgMap org, HealthMonitor health, IWebHostEnvironment env)
    {
        _o = o; _store = store; _org = org; _health = health;
        _root = Path.GetFullPath(Path.Combine(env.ContentRootPath, o.FolderPath));
    }

    public async Task<int> SyncAllAsync(string trigger, bool force, CancellationToken ct)
    {
        if (!Directory.Exists(_root)) { _health.Fail("azdo", $"התיקייה לא נמצאה: {_root}"); return 0; }
        _health.Ok("azdo", $"מקור: תיקייה מקומית {_root}");
        var changed = 0;
        foreach (var repoDir in Directory.GetDirectories(_root))
        {
            ct.ThrowIfCancellationRequested();
            var repo = Path.GetFileName(repoDir);
            var key = $"folder/{repo}";
            var files = Directory.EnumerateFiles(repoDir, "*.md", SearchOption.AllDirectories)
                .Select(f => (Rel: "/" + Path.GetRelativePath(repoDir, f).Replace('\\', '/'), Full: f))
                .Where(x => AidlcPaths.IsRelevant(x.Rel.TrimStart('/')))
                .OrderBy(x => x.Rel, StringComparer.Ordinal).ToList();

            // "commit" מדומה: גיבוב של הנתיבים, הגדלים וזמני השינוי
            var sig = string.Join('\n', files.Select(f => { var i = new FileInfo(f.Full); return $"{f.Rel}|{i.Length}|{i.LastWriteTimeUtc.Ticks}"; }));
            var head = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(sig)))[..12].ToLowerInvariant();
            var prev = await _store.GetRepoAsync(key, ct);
            if (!force && prev?.Head == head) continue;

            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var raw = new List<RawFile>();
            foreach (var f in files) raw.Add(new RawFile(f.Rel, head, await File.ReadAllTextAsync(f.Full, ct)));
            var errors = new List<string>();
            var intents = new List<IntentRecord>();
            foreach (var g in AidlcPaths.Group(raw.Select(f => (f.Path.TrimStart('/'), f.Text))))
            {
                var id = $"{repo}/{g.Space}/{g.Label}";
                try { intents.Add(AidlcParser.BuildIntent(id, repo, g.Space, g.Label, g.StateMd!, g.Audits.Select(a => a.Text), now, _org.Find(id, g.Label, repo))); }
                catch (Exception ex) { errors.Add($"{id}: {ex.Message}"); }
            }
            if (errors.Count > 0) _health.Fail("parser", errors[0]); else _health.Ok("parser", $"{intents.Count} intents ב-{repo}");
            await _store.SaveRepoAsync(new(key, repo, head, AidlcParser.Iso(now)!, raw, intents.Select(i => i.Id).ToList()), intents, ct);
            _health.Ok("storage", $"נכתב: {key}");
            await _store.AppendLogAsync(new(AidlcParser.Iso(now)!, trigger, key, head, intents.Count, raw.Count, errors), ct);
            changed++;
        }
        return changed;
    }
}
