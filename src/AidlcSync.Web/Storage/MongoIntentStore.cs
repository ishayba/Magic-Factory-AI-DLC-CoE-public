// Unified Portal AI-DLC · AidlcSync
using System.Text.Json;
using System.Text.Json.Nodes;
using AidlcSync.Model;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;

namespace AidlcSync.Storage;

/// <summary>
/// ספק Mongo: אוספים intents, repos, syncLog. המסמכים נשמרים באותו JSON של ספק הקובץ,
/// כדי שה-API יחזיר תשובה זהה בשני הספקים. מופעל ב-Storage:Provider = "Mongo".
/// </summary>
public sealed class MongoIntentStore : IIntentStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly JsonWriterSettings Relaxed = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson };

    private readonly IMongoCollection<BsonDocument> _intents, _repos, _log, _settings;

    public MongoIntentStore(string connectionString, string database)
    {
        var db = new MongoClient(connectionString).GetDatabase(database);
        _intents = db.GetCollection<BsonDocument>("intents");
        _repos = db.GetCollection<BsonDocument>("repos");
        _log = db.GetCollection<BsonDocument>("syncLog");
        _settings = db.GetCollection<BsonDocument>("settings");
        _intents.Indexes.CreateMany(new[]
        {
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("status")),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("lifecyclePhase")),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("org.team")),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("repoKey")),
        });
        _log.Indexes.CreateOne(new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Descending("atDate"),
            new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(90) }));
    }

    public string ProviderName => "Mongo";

    private static BsonDocument ToBson<T>(T value, string id)
    {
        var doc = BsonDocument.Parse(JsonSerializer.Serialize(value, Json));
        doc["_id"] = id;
        return doc;
    }

    private static T FromBson<T>(BsonDocument doc)
    {
        doc.Remove("_id"); doc.Remove("repoKey"); doc.Remove("atDate");
        return JsonSerializer.Deserialize<T>(doc.ToJson(Relaxed), Json)!;
    }

    public async Task<PortalData> GetPortalDataAsync(CancellationToken ct = default)
    {
        var docs = await _intents.Find(FilterDefinition<BsonDocument>.Empty).Sort(Builders<BsonDocument>.Sort.Ascending("_id")).ToListAsync(ct);
        var last = await _repos.Find(FilterDefinition<BsonDocument>.Empty).Sort(Builders<BsonDocument>.Sort.Descending("syncedAt")).Limit(1).FirstOrDefaultAsync(ct);
        var asOf = last?["syncedAt"].AsString ?? "";
        return new PortalData(1, asOf, "azure-devops", docs.Select(FromBson<IntentRecord>).ToList());
    }

    public async Task<IntentRecord?> GetIntentAsync(string id, CancellationToken ct = default)
    {
        var d = await _intents.Find(Builders<BsonDocument>.Filter.Eq("_id", id)).FirstOrDefaultAsync(ct);
        return d is null ? null : FromBson<IntentRecord>(d);
    }

    public async Task<IReadOnlyList<RepoSnapshot>> GetReposAsync(CancellationToken ct = default) =>
        (await _repos.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(ct)).Select(FromBson<RepoSnapshot>).ToList();

    public async Task<RepoSnapshot?> GetRepoAsync(string repoKey, CancellationToken ct = default)
    {
        var d = await _repos.Find(Builders<BsonDocument>.Filter.Eq("_id", repoKey)).FirstOrDefaultAsync(ct);
        return d is null ? null : FromBson<RepoSnapshot>(d);
    }

    public async Task SaveRepoAsync(RepoSnapshot snapshot, IReadOnlyList<IntentRecord> intents, CancellationToken ct = default)
    {
        var ids = intents.Select(i => i.Id).ToList();
        foreach (var i in intents)
        {
            var doc = ToBson(i, i.Id);
            doc["repoKey"] = snapshot.RepoKey;
            await _intents.ReplaceOneAsync(Builders<BsonDocument>.Filter.Eq("_id", i.Id), doc, new ReplaceOptions { IsUpsert = true }, ct);
        }
        // intents של הריפו שכבר לא קיימים בו
        await _intents.DeleteManyAsync(Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("repoKey", snapshot.RepoKey),
            Builders<BsonDocument>.Filter.Nin("_id", ids)), ct);
        await _repos.ReplaceOneAsync(Builders<BsonDocument>.Filter.Eq("_id", snapshot.RepoKey), ToBson(snapshot, snapshot.RepoKey),
            new ReplaceOptions { IsUpsert = true }, ct);
    }

    public async Task AppendLogAsync(SyncLogEntry entry, CancellationToken ct = default)
    {
        var doc = BsonDocument.Parse(JsonSerializer.Serialize(entry, Json));
        doc["atDate"] = DateTime.UtcNow;   // ל-TTL של 90 יום
        await _log.InsertOneAsync(doc, cancellationToken: ct);
    }

    public async Task<JsonObject?> GetSettingsAsync(string key, CancellationToken ct = default)
    {
        var d = await _settings.Find(Builders<BsonDocument>.Filter.Eq("_id", key)).FirstOrDefaultAsync(ct);
        if (d is null) return null;
        d.Remove("_id");
        return JsonNode.Parse(d.ToJson(Relaxed)) as JsonObject;
    }

    public async Task SaveSettingsAsync(string key, JsonObject value, CancellationToken ct = default)
    {
        var doc = BsonDocument.Parse(value.ToJsonString());
        doc["_id"] = key;
        await _settings.ReplaceOneAsync(Builders<BsonDocument>.Filter.Eq("_id", key), doc, new ReplaceOptions { IsUpsert = true }, ct);
    }

    public async Task<IReadOnlyList<(string Key, JsonObject Value)>> ListSettingsAsync(string prefix, CancellationToken ct = default)
    {
        var docs = await _settings.Find(Builders<BsonDocument>.Filter.Regex("_id", new BsonRegularExpression("^" + System.Text.RegularExpressions.Regex.Escape(prefix)))).ToListAsync(ct);
        return docs.Select(d => { var k = d["_id"].AsString; d.Remove("_id"); return (k, (JsonObject)JsonNode.Parse(d.ToJson(Relaxed))!); }).ToList();
    }

    public async Task<IReadOnlyList<SyncLogEntry>> GetLogAsync(int take, CancellationToken ct = default) =>
        (await _log.Find(FilterDefinition<BsonDocument>.Empty).Sort(Builders<BsonDocument>.Sort.Descending("atDate")).Limit(take).ToListAsync(ct))
        .Select(FromBson<SyncLogEntry>).ToList();
}
