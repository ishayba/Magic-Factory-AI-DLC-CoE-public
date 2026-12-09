// Unified Portal AI-DLC · AidlcSync
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AidlcSync.Model;
using AidlcSync.Parsing;

namespace AidlcSync.Storage;

/// <summary>
/// ספק JSON: קובץ אחד מאוחד (Storage:Json:Path). כתיבה אטומית – קובץ זמני ואז החלפה,
/// כך שקורא אף פעם לא רואה קובץ חצי-כתוב. כותב יחיד בכל רגע (SemaphoreSlim).
/// </summary>
public sealed class JsonIntentStore : IIntentStore
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private sealed class Doc
    {
        public int SchemaVersion { get; set; } = 1;
        public string AsOf { get; set; } = "";
        public string Source { get; set; } = "azure-devops";
        public List<IntentRecord> Intents { get; set; } = new();
        public Dictionary<string, RepoSnapshot> Repos { get; set; } = new();
        public List<SyncLogEntry> SyncLog { get; set; } = new();
        public Dictionary<string, JsonObject> Settings { get; set; } = new();
    }

    private readonly string _path;
    private readonly int _logKeep;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Doc? _cache;

    public JsonIntentStore(string path, int logKeep = 500)
    {
        _path = path;
        _logKeep = logKeep;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    public string ProviderName => "Json";

    private async Task<Doc> LoadAsync(CancellationToken ct)
    {
        if (_cache is not null) return _cache;
        if (!File.Exists(_path)) return _cache = new Doc();
        await using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return _cache = await JsonSerializer.DeserializeAsync<Doc>(fs, Json, ct) ?? new Doc();
    }

    private async Task WriteAsync(Doc doc, CancellationToken ct)
    {
        doc.AsOf = AidlcParser.Iso(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())!;
        var tmp = _path + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(doc, Json), new UTF8Encoding(false), ct);
        File.Move(tmp, _path, overwrite: true);
    }

    public async Task<PortalData> GetPortalDataAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var d = await LoadAsync(ct);
            return new PortalData(d.SchemaVersion, d.AsOf, d.Source, d.Intents.ToList());
        }
        finally { _gate.Release(); }
    }

    public async Task<IntentRecord?> GetIntentAsync(string id, CancellationToken ct = default) =>
        (await GetPortalDataAsync(ct)).Intents.FirstOrDefault(i => i.Id == id);

    public async Task<IReadOnlyList<RepoSnapshot>> GetReposAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return (await LoadAsync(ct)).Repos.Values.ToList(); }
        finally { _gate.Release(); }
    }

    public async Task<RepoSnapshot?> GetRepoAsync(string repoKey, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return (await LoadAsync(ct)).Repos.GetValueOrDefault(repoKey); }
        finally { _gate.Release(); }
    }

    public async Task SaveRepoAsync(RepoSnapshot snapshot, IReadOnlyList<IntentRecord> intents, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var d = await LoadAsync(ct);
            var old = d.Repos.TryGetValue(snapshot.RepoKey, out var prev) ? prev.IntentIds.ToHashSet() : new HashSet<string>();
            var fresh = intents.Select(i => i.Id).ToHashSet();
            d.Intents.RemoveAll(i => old.Contains(i.Id) || fresh.Contains(i.Id));
            d.Intents.AddRange(intents);
            d.Intents.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            d.Repos[snapshot.RepoKey] = snapshot;
            await WriteAsync(d, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task AppendLogAsync(SyncLogEntry entry, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var d = await LoadAsync(ct);
            d.SyncLog.Insert(0, entry);
            if (d.SyncLog.Count > _logKeep) d.SyncLog.RemoveRange(_logKeep, d.SyncLog.Count - _logKeep);
            await WriteAsync(d, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<JsonObject?> GetSettingsAsync(string key, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return (await LoadAsync(ct)).Settings.TryGetValue(key, out var v) ? (JsonObject)v.DeepClone() : null; }
        finally { _gate.Release(); }
    }

    public async Task SaveSettingsAsync(string key, JsonObject value, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var d = await LoadAsync(ct);
            d.Settings[key] = (JsonObject)value.DeepClone();
            await WriteAsync(d, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<(string Key, JsonObject Value)>> ListSettingsAsync(string prefix, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return (await LoadAsync(ct)).Settings.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(kv => (kv.Key, (JsonObject)kv.Value.DeepClone())).ToList(); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<SyncLogEntry>> GetLogAsync(int take, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return (await LoadAsync(ct)).SyncLog.Take(take).ToList(); }
        finally { _gate.Release(); }
    }
}
