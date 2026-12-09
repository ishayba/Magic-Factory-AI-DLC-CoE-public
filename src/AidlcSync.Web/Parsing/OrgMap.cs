// Unified Portal AI-DLC · AidlcSync
using System.Text.Json;

namespace AidlcSync.Parsing;

/// <summary>שיוך ארגוני ל-intent. AI-DLC לא שומר את הפרטים האלה.</summary>
public sealed record OrgEntry(string? Title, string? Team, string? Unit, string? Approver, string? ApproverEmail = null, string? TeamLeadEmail = null);

/// <summary>קורא את org-map.json מחדש כשהקובץ משתנה. חיפוש לפי id, אחר כך label, אחר כך שם הריפו.</summary>
public sealed class OrgMap
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _path;
    private Dictionary<string, OrgEntry> _map = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _stamp;

    public OrgMap(string path) => _path = path;

    public OrgEntry? Find(string id, string label, string repo)
    {
        Reload();
        return _map.GetValueOrDefault(id) ?? _map.GetValueOrDefault(label) ?? _map.GetValueOrDefault(repo);
    }

    private void Reload()
    {
        if (!File.Exists(_path)) { _map = new(StringComparer.OrdinalIgnoreCase); return; }
        var stamp = File.GetLastWriteTimeUtc(_path);
        if (stamp == _stamp) return;
        var raw = JsonSerializer.Deserialize<Dictionary<string, OrgEntry>>(File.ReadAllText(_path), Json) ?? new();
        _map = new(raw, StringComparer.OrdinalIgnoreCase);
        _stamp = stamp;
    }
}

/// <summary>זיהוי נתיבי AI-DLC וקיבוץ הקבצים לפי intent.</summary>
public static class AidlcPaths
{
    // aidlc/spaces/{space}/intents/{label}/aidlc-state.md  או  .../audit/{file}.md
    private static readonly System.Text.RegularExpressions.Regex Rx = new(
        @"^/?aidlc/spaces/(?<space>[^/]+)/intents/(?<label>[^/]+)/(?<file>aidlc-state\.md|audit/[^/]+\.md)$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    public static bool IsRelevant(string path) => Rx.IsMatch(path);

    public sealed record IntentFiles(string Space, string Label, string? StateMd, List<(string Path, string Text)> Audits);

    public static IEnumerable<IntentFiles> Group(IEnumerable<(string Path, string Text)> files)
    {
        var groups = new Dictionary<(string, string), IntentFiles>();
        foreach (var (path, text) in files)
        {
            var m = Rx.Match(path);
            if (!m.Success) continue;
            var key = (m.Groups["space"].Value, m.Groups["label"].Value);
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = new(key.Item1, key.Item2, null, new());
            if (m.Groups["file"].Value == "aidlc-state.md") groups[key] = g = g with { StateMd = text };
            else g.Audits.Add((path, text));
        }
        foreach (var g in groups.Values)
        {
            g.Audits.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            if (g.StateMd is not null) yield return g;   // intent בלי קובץ מצב לא מוצג
        }
    }
}
