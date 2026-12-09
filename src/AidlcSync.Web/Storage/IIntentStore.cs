// Unified Portal AI-DLC · AidlcSync
using System.Text.Json.Nodes;
using AidlcSync.Model;

namespace AidlcSync.Storage;

/// <summary>
/// ממשק אחסון אחד לשני הספקים. בחירת הספק: Storage:Provider = "Json" | "Mongo".
/// כל ריפו נשמר כיחידה אחת: הקבצים המקוריים שלו וה-intents שנגזרו מהם.
/// </summary>
public interface IIntentStore
{
    Task<PortalData> GetPortalDataAsync(CancellationToken ct = default);
    Task<IntentRecord?> GetIntentAsync(string id, CancellationToken ct = default);
    Task<IReadOnlyList<RepoSnapshot>> GetReposAsync(CancellationToken ct = default);
    Task<RepoSnapshot?> GetRepoAsync(string repoKey, CancellationToken ct = default);

    /// <summary>מחליף את כל מה שנשמר לריפו: קבצים ו-intents. intents שנעלמו מהריפו נמחקים.</summary>
    Task SaveRepoAsync(RepoSnapshot snapshot, IReadOnlyList<IntentRecord> intents, CancellationToken ct = default);

    Task AppendLogAsync(SyncLogEntry entry, CancellationToken ct = default);
    Task<IReadOnlyList<SyncLogEntry>> GetLogAsync(int take, CancellationToken ct = default);
    /// <summary>הגדרות שמנהלי ה-CoE שומרים, למשל הנחות החישוב בתמונת ההנהלה (key = "exec").</summary>
    Task<JsonObject?> GetSettingsAsync(string key, CancellationToken ct = default);
    Task SaveSettingsAsync(string key, JsonObject value, CancellationToken ct = default);
    /// <summary>כל ההגדרות שהמפתח שלהן מתחיל בקידומת (למשל "lomda/" – התקדמות הלומדה).</summary>
    Task<IReadOnlyList<(string Key, JsonObject Value)>> ListSettingsAsync(string prefix, CancellationToken ct = default);

    string ProviderName { get; }
}
