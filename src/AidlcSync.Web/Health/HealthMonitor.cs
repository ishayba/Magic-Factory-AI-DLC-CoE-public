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
