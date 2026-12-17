// Unified Portal AI-DLC · AidlcSync
using System.Threading.Channels;
using AidlcSync.AzureDevOps;
using AidlcSync.Health;
using AidlcSync.Ops;
using AidlcSync.Model;
using AidlcSync.Parsing;
using AidlcSync.Storage;

namespace AidlcSync.Sync;

public sealed class TriggerOptions
{
    public bool Webhook { get; set; } = true;
    public bool Polling { get; set; } = false;
    public int PollMinutes { get; set; } = 5;
    public int NightlyResyncHour { get; set; } = 2;
}

/// <summary>בקשה לסנכרן. Repo (Azure DevOps) או GitHubRepo (owner/name); שניהם null = כל המקורות.</summary>
public sealed record SyncRequest(string Trigger, AzdoRepo? Repo, bool Force = false, string? GitHubRepo = null);

/// <summary>
/// סנכרון ריפו: קורא את רשימת הקבצים תחת /aidlc בראש הענף, מוריד רק קבצים שה-objectId שלהם השתנה,
/// מפרק, ושומר. אידמפוטנטי – אותו commit פעמיים לא משנה דבר.
/// </summary>
public sealed class RepoSyncService
{
    private readonly AzdoClient _azdo;
    private readonly IIntentStore _store;
    private readonly OrgMap _org;
    private readonly AzdoOptions _o;
    private readonly ILogger<RepoSyncService> _log;
    private readonly HealthMonitor _health;

    public RepoSyncService(AzdoClient azdo, IIntentStore store, OrgMap org, AzdoOptions o, ILogger<RepoSyncService> log, HealthMonitor health)
    { _azdo = azdo; _store = store; _org = org; _o = o; _log = log; _health = health; }

    public static string KeyOf(AzdoRepo r) => $"{r.Project}/{r.Name}";

    public async Task<IReadOnlyList<AzdoRepo>> AllReposAsync(CancellationToken ct)
    {
        var all = new List<AzdoRepo>();
        foreach (var p in _o.Projects) all.AddRange(await _azdo.ListReposAsync(p, ct));
        return all;
    }

    /// <returns>true אם משהו נשמר; false אם הריפו לא השתנה.</returns>
    public async Task<bool> SyncRepoAsync(AzdoRepo repo, string trigger, bool force, CancellationToken ct)
    {
        var key = KeyOf(repo);
        var errors = new List<string>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var prev = await _store.GetRepoAsync(key, ct);
        var head = await _azdo.GetHeadAsync(repo, ct);
        if (head is null)
        {
            if (prev is null) return false;
            await _store.SaveRepoAsync(new(key, repo.Name, null, AidlcParser.Iso(now)!, Array.Empty<RawFile>(), Array.Empty<string>()), Array.Empty<IntentRecord>(), ct);
            return true;
        }
        if (!force && prev?.Head == head.Value.Head) return false;   // שום דבר לא השתנה

        var items = await _azdo.ListAidlcFilesAsync(repo, head.Value.Head, ct) ?? Array.Empty<AzdoItem>();
        var known = prev?.Files.ToDictionary(f => f.Path) ?? new Dictionary<string, RawFile>();
        var files = new List<RawFile>();
        var fetched = 0;
        foreach (var it in items.Where(i => AidlcPaths.IsRelevant(i.Path.TrimStart('/'))))
        {
            if (known.TryGetValue(it.Path, out var k) && k.ObjectId == it.ObjectId) { files.Add(k); continue; }
            try
            {
                files.Add(new RawFile(it.Path, it.ObjectId, await _azdo.GetFileAsync(repo, it.Path, head.Value.Head, ct)));
                fetched++;
            }
            catch (Exception ex) { errors.Add($"{it.Path}: {ex.Message}"); }
        }

        var intents = new List<IntentRecord>();
        foreach (var g in AidlcPaths.Group(files.Select(f => (f.Path.TrimStart('/'), f.Text))))
        {
            var id = $"{repo.Name}/{g.Space}/{g.Label}";
            try
            {
                intents.Add(AidlcParser.BuildIntent(id, repo.Name, g.Space, g.Label, g.StateMd!,
                    g.Audits.Select(a => a.Text), now, _org.Find(id, g.Label, repo.Name)));
            }
            catch (Exception ex) { errors.Add($"{id}: {ex.Message}"); }
        }

        if (errors.Count > 0) _health.Fail("parser", $"{key}: {errors[0]}");
        else _health.Ok("parser", $"{intents.Count} intents ב-{key}");
        try
        {
            await _store.SaveRepoAsync(new(key, repo.Name, head.Value.Head, AidlcParser.Iso(now)!, files, intents.Select(i => i.Id).ToList()), intents, ct);
            _health.Ok("storage", $"נכתב: {key}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _health.Fail("storage", ex.Message); throw; }
        await _store.AppendLogAsync(new(AidlcParser.Iso(now)!, trigger, key, head.Value.Head, intents.Count, fetched, errors), ct);
        _log.LogInformation("Synced {Repo} at {Head}: {Intents} intents, {Fetched} files fetched, {Errors} errors", key, head.Value.Head, intents.Count, fetched, errors.Count);
        return true;
    }
}

/// <summary>
/// תור בקשות הסנכרון. ב-IIS: תור בזיכרון שה-SyncWorker מעבד ברקע.
/// ב-Lambda: SQS, ופונקציית ה-jobs מעבדת (Hosting/LambdaJobs.cs).
/// ה-webhook רק מכניס בקשה וחוזר מיד.
/// </summary>
public interface ISyncQueue
{
    ValueTask EnqueueAsync(SyncRequest r);
    int Pending { get; }
}

public sealed class SyncQueue : ISyncQueue
{
    private readonly Channel<SyncRequest> _ch = Channel.CreateUnbounded<SyncRequest>(new() { SingleReader = true });
    public ValueTask EnqueueAsync(SyncRequest r) => _ch.Writer.WriteAsync(r);
    public ChannelReader<SyncRequest> Reader => _ch.Reader;
    public int Pending => _ch.Reader.CanCount ? _ch.Reader.Count : 0;
}

/// <summary>
/// מעבד בקשת סנכרון אחת לפי Source:Mode. אותו קוד ב-IIS (SyncWorker) וב-Lambda (LambdaJobs).
/// </summary>
public sealed class SyncProcessor
{
    private readonly IServiceProvider _sp;
    private readonly SourceOptions _src;
    private readonly HealthMonitor _health;
    private readonly ILogger<SyncProcessor> _log;

    public SyncProcessor(IServiceProvider sp, SourceOptions src, HealthMonitor health, ILogger<SyncProcessor> log)
    { _sp = sp; _src = src; _health = health; _log = log; }

    public async Task ProcessAsync(SyncRequest req, CancellationToken ct)
    {
        using var scope = _sp.CreateScope();
        var sp = scope.ServiceProvider;
        try
        {
            if (_src.IsFolder)
            {
                _health.Busy("worker", $"סורק תיקייה מקומית ({req.Trigger})");
                var n = await sp.GetRequiredService<FolderSyncService>().SyncAllAsync(req.Trigger, req.Force, ct);
                _health.Ok("worker", $"נבדק: {n} ריפו השתנו");
                if (n > 0) _health.MarkSynced();
                return;
            }
            if (_src.IsGitHub)
            {
                _health.Busy("worker", $"מסנכרן מ-GitHub ({req.Trigger})");
                var n = await sp.GetRequiredService<GitHubSyncService>().SyncAsync(req.GitHubRepo, req.Trigger, req.Force, ct);
                _health.Ok("worker", $"נבדק: {n} ריפו השתנו");
                if (n > 0) _health.MarkSynced();
                return;
            }
            var sync = sp.GetRequiredService<RepoSyncService>();
            var repos = req.Repo is null ? await sync.AllReposAsync(ct) : new[] { req.Repo };
            foreach (var r in repos)
            {
                _health.Busy("worker", $"מסנכרן {RepoSyncService.KeyOf(r)} ({req.Trigger})");
                try { var changed = await sync.SyncRepoAsync(r, req.Trigger, req.Force, ct); _health.Ok("worker", $"נבדק אחרון: {RepoSyncService.KeyOf(r)}"); if (changed) _health.MarkSynced(); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _health.Fail("worker", $"{RepoSyncService.KeyOf(r)}: {ex.Message}");
                    _log.LogError(ex, "Sync failed for {Repo}", RepoSyncService.KeyOf(r));
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _health.Fail("worker", ex.Message);
            _log.LogError(ex, "Sync request {Trigger} failed", req.Trigger);
        }
    }

    /// <summary>משימות התפעול: התראות שערים ותקלות, ותמונת מגמה יומית.</summary>
    public async Task RunOpsAsync(CancellationToken ct)
    {
        try { using var s = _sp.CreateScope(); await s.ServiceProvider.GetRequiredService<OpsJobs>().RunAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Ops jobs failed"); }
    }

    /// <summary>איזה סנכרון לבקש בסבב תזמון: לילי מלא, polling זול, או כלום.</summary>
    public SyncRequest? TickRequest(bool nightly, bool polling) =>
        nightly ? new SyncRequest("nightly", null, Force: true)
        : polling || _src.IsFolder ? new SyncRequest("polling", null)
        : null;
}

/// <summary>מעבד את התור, וגם מריץ Polling וסנכרון לילי לפי ההגדרות. רץ רק מחוץ ל-Lambda (IIS / Kestrel).</summary>
public sealed class SyncWorker : BackgroundService
{
    private readonly SyncQueue _q;
    private readonly SyncProcessor _p;
    private readonly TriggerOptions _t;
    private readonly SourceOptions _src;

    public SyncWorker(SyncQueue q, SyncProcessor p, TriggerOptions t, SourceOptions src)
    { _q = q; _p = p; _t = t; _src = src; }

    protected override Task ExecuteAsync(CancellationToken ct) => Task.WhenAll(ProcessAsync(ct), ScheduleAsync(ct));

    private async Task ProcessAsync(CancellationToken ct)
    {
        await foreach (var req in _q.Reader.ReadAllAsync(ct)) await _p.ProcessAsync(req, ct);
    }

    private async Task ScheduleAsync(CancellationToken ct)
    {
        var lastNightly = DateOnly.FromDateTime(DateTime.Now);
        await _q.EnqueueAsync(new SyncRequest("startup", null));   // סנכרון מלא בעלייה
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, _t.PollMinutes)), ct);
            var today = DateOnly.FromDateTime(DateTime.Now);
            var nightly = today != lastNightly && DateTime.Now.Hour >= _t.NightlyResyncHour;
            if (nightly) lastNightly = today;
            await _p.RunOpsAsync(ct);
            // Polling זול: לכל ריפו נבדק רק ה-commit בראש הענף; ריפו שלא השתנה נעצר מיד.
            // דרך התור, כדי שסנכרון אחד ירוץ בכל פעם
            if (_p.TickRequest(nightly, _t.Polling) is { } r) await _q.EnqueueAsync(r);
        }
    }
}
