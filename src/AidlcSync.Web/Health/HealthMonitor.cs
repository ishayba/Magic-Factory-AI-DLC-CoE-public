// Unified Portal AI-DLC · AidlcSync
using System.Collections.Concurrent;
using AidlcSync.Parsing;

namespace AidlcSync.Health;

/// <summary>מצב רכיב אחד, כפי שמוצג בתצוגת הארכיטקטורה בפורטל.</summary>
public sealed record ComponentHealth(string Status, string? Message, string? LastOk, string? LastError, string? LastAt, bool Busy, string? ErrorSince);

/// <summary>
/// רושם את מצב כל רכיב בזמן אמת: azdo, webhook, worker, parser, storage.
/// סטטוס: ok, error (השגיאה האחרונה מאוחרת מההצלחה האחרונה), idle (עוד לא פעל).
/// </summary>
public sealed class HealthMonitor
{
    private sealed class State
    {
        public long? LastOk, LastError, LastAt, ErrorSince;
        public string? Message;
        public bool Busy;
    }

    private readonly ConcurrentDictionary<string, State> _s = new();
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public void Ok(string component, string? message = null)
    {
        var s = _s.GetOrAdd(component, _ => new State());
        lock (s) { s.LastOk = s.LastAt = Now; s.Message = message; s.Busy = false; s.ErrorSince = null; }
    }

    public void Fail(string component, string message)
    {
        var s = _s.GetOrAdd(component, _ => new State());
        lock (s) { s.LastError = s.LastAt = Now; s.ErrorSince ??= s.LastError; s.Message = message; s.Busy = false; }
    }

    public void Busy(string component, string message)
    {
        var s = _s.GetOrAdd(component, _ => new State());
        lock (s) { s.LastAt = Now; s.Message = message; s.Busy = true; }
    }

    private long? _lastSync;
    /// <summary>זמן הסנכרון האחרון ששינה משהו. הפורטל מזהה בו שינוי ומרענן.</summary>
    public string? LastSync => AidlcParser.Iso(_lastSync);
    public void MarkSynced() => _lastSync = Now;

    /// <summary>
    /// ב-Lambda כל מופע מחזיק זיכרון משלו, ולכן פונקציית ה-jobs שומרת את המצב באחסון בסוף כל הרצה,
    /// ופונקציית ה-web קוראת אותו לתצוגת הארכיטקטורה. ב-IIS אין בזה צורך.
    /// </summary>
    public System.Text.Json.Nodes.JsonObject Export()
    {
        var comps = new System.Text.Json.Nodes.JsonObject();
        foreach (var (k, s) in _s)
            lock (s) comps[k] = new System.Text.Json.Nodes.JsonObject { ["lastOk"] = s.LastOk, ["lastError"] = s.LastError, ["lastAt"] = s.LastAt, ["errorSince"] = s.ErrorSince, ["message"] = s.Message };
        return new System.Text.Json.Nodes.JsonObject { ["lastSync"] = _lastSync, ["components"] = comps };
    }

    /// <summary>ממזג מצב שמור: לכל רכיב נשאר המידע העדכני יותר (לפי lastAt).</summary>
    public void Import(System.Text.Json.Nodes.JsonObject? saved)
    {
        if (saved is null) return;
        if (saved["lastSync"]?.GetValue<long>() is long ls && (_lastSync is null || ls > _lastSync)) _lastSync = ls;
        if (saved["components"] is not System.Text.Json.Nodes.JsonObject comps) return;
        foreach (var (k, n) in comps)
        {
            if (n is not System.Text.Json.Nodes.JsonObject c) continue;
            var s = _s.GetOrAdd(k, _ => new State());
            lock (s)
            {
                var at = c["lastAt"]?.GetValue<long>();
                if (at is null || (s.LastAt is not null && s.LastAt >= at)) continue;
                s.LastOk = c["lastOk"]?.GetValue<long>(); s.LastError = c["lastError"]?.GetValue<long>();
                s.LastAt = at; s.ErrorSince = c["errorSince"]?.GetValue<long>(); s.Message = c["message"]?.GetValue<string>(); s.Busy = false;
            }
        }
    }

    public IReadOnlyDictionary<string, ComponentHealth> Snapshot() =>
        _s.ToDictionary(kv => kv.Key, kv =>
        {
            var s = kv.Value;
            lock (s)
            {
                var status = s.LastError is not null && (s.LastOk is null || s.LastError > s.LastOk) ? "error"
                           : s.LastOk is not null || s.Busy ? "ok" : "idle";
                return new ComponentHealth(status, s.Message, AidlcParser.Iso(s.LastOk), AidlcParser.Iso(s.LastError), AidlcParser.Iso(s.LastAt), s.Busy, AidlcParser.Iso(s.ErrorSince));
            }
        });
}
