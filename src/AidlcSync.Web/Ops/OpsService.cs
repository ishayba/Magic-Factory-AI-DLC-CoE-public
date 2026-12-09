// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// משימות תפעול שרצות ברקע, בכל סבב של ה-SyncWorker:
//   1. התראה על שערי אישור שפתוחים יותר מהיעד (slaHours בהנחות החישוב) – פעם אחת לכל שער
//   2. התראה ל-CoE כשרכיב בארכיטקטורה בתקלה יותר מ-Notifications:HealthAlertMinutes
//   3. תמונת מצב יומית למגמה (settings "trends")
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json.Nodes;
using AidlcSync.Health;
using AidlcSync.Model;
using AidlcSync.Parsing;
using AidlcSync.Storage;

namespace AidlcSync.Ops;

public sealed class NotificationOptions
{
    /// <summary>כתובת Workflows (Teams) של ערוץ ה-CoE. ריק = בלי Teams.</summary>
    public string? TeamsWebhookUrl { get; set; }
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 25;
    public string From { get; set; } = "aidlc-portal@corp.local";
    /// <summary>מקבלי ההתראות של ה-CoE (תקלות ושערים שאין להם מאשר ממופה).</summary>
    public List<string> CoeEmails { get; set; } = new();
    public bool GateAlerts { get; set; } = true;
    public bool HealthAlerts { get; set; } = true;
    public int HealthAlertMinutes { get; set; } = 10;
    /// <summary>כתובת הפורטל, לקישור בהודעה.</summary>
    public string PortalUrl { get; set; } = "https://aidlc.corp.local/";
}

public sealed record OverdueGate(string IntentId, string Title, string Stage, string StageName, string OpenedAt, double Hours, string? Approver, string? ApproverEmail, string? TeamLeadEmail);

public sealed class Notifier
{
    private readonly NotificationOptions _o;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<Notifier> _log;
    public Notifier(NotificationOptions o, IHttpClientFactory http, ILogger<Notifier> log) { _o = o; _http = http; _log = log; }

    public bool Configured => !string.IsNullOrWhiteSpace(_o.TeamsWebhookUrl) || !string.IsNullOrWhiteSpace(_o.SmtpHost);

    /// <summary>שולח ל-Teams (כרטיס Adaptive פשוט) ובמייל. כשל באחד לא עוצר את השני.</summary>
    public async Task SendAsync(string title, string text, IEnumerable<string> emails, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(_o.TeamsWebhookUrl))
        {
            try
            {
                var card = new
                {
                    type = "message",
                    attachments = new[] { new { contentType = "application/vnd.microsoft.card.adaptive", content = new
                    {
                        type = "AdaptiveCard", version = "1.4", rtl = true,
                        body = new object[] {
                            new { type = "TextBlock", text = title, weight = "Bolder", size = "Medium", wrap = true },
                            new { type = "TextBlock", text, wrap = true } },
                        actions = new object[] { new { type = "Action.OpenUrl", title = "פתיחת מפעל הקסם", url = _o.PortalUrl } },
                    } } },
                };
                using var res = await _http.CreateClient("notify").PostAsJsonAsync(_o.TeamsWebhookUrl, card, ct);
                res.EnsureSuccessStatusCode();
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Teams notification failed"); }
        }
        var to = emails.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!string.IsNullOrWhiteSpace(_o.SmtpHost) && to.Count > 0)
        {
            try
            {
                using var msg = new MailMessage { From = new MailAddress(_o.From), Subject = title, Body = $"{text}\n\n{_o.PortalUrl}", BodyEncoding = System.Text.Encoding.UTF8, SubjectEncoding = System.Text.Encoding.UTF8 };
                foreach (var t in to) msg.To.Add(t);
                using var smtp = new SmtpClient(_o.SmtpHost, _o.SmtpPort) { UseDefaultCredentials = true };
                await smtp.SendMailAsync(msg, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Email notification failed"); }
        }
    }
}

public sealed class OpsJobs
{
    private readonly IIntentStore _store;
    private readonly Notifier _notify;
    private readonly NotificationOptions _o;
    private readonly HealthMonitor _health;
    private readonly OrgMap _org;

    public OpsJobs(IIntentStore store, Notifier notify, NotificationOptions o, HealthMonitor health, OrgMap org)
    { _store = store; _notify = notify; _o = o; _health = health; _org = org; }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public async Task<double> SlaHoursAsync(CancellationToken ct)
    {
        var exec = await _store.GetSettingsAsync("exec", ct);
        return exec?["slaHours"] is JsonValue v && v.TryGetValue<double>(out var h) && h > 0 ? h : 48;
    }

    /// <summary>שערים פתוחים מעבר ליעד – גם לתצוגה במסך הניהול.</summary>
    public async Task<IReadOnlyList<OverdueGate>> OverdueAsync(CancellationToken ct)
    {
        var sla = await SlaHoursAsync(ct);
        var data = await _store.GetPortalDataAsync(ct);
        var list = new List<OverdueGate>();
        foreach (var i in data.Intents.Where(i => i.Running && i.Waiting?.GateOpenedAt is not null))
        {
            var opened = AidlcParser.ParseTime(i.Waiting!.GateOpenedAt)!.Value;
            var hours = (Now - opened) / 3_600_000.0;
            if (hours < sla) continue;
            var org = _org.Find(i.Id, i.Label, i.Repo);
            var name = AidlcCatalog.BySlug.TryGetValue(i.Waiting.Stage, out var d) ? $"{d.Num} {d.Name}" : i.Waiting.Stage;
            list.Add(new(i.Id, i.Title, i.Waiting.Stage, name, i.Waiting.GateOpenedAt!, Math.Round(hours, 1), i.Org.Approver, org?.ApproverEmail, org?.TeamLeadEmail));
        }
        return list.OrderByDescending(x => x.Hours).ToList();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await SnapshotTrendAsync(ct);
        if (!_notify.Configured) return;
        if (_o.GateAlerts) await GateAlertsAsync(ct);
        if (_o.HealthAlerts) await HealthAlertsAsync(ct);
    }

    private async Task GateAlertsAsync(CancellationToken ct)
    {
        var sent = await _store.GetSettingsAsync("notified", ct) ?? new JsonObject();
        var changed = false;
        foreach (var g in await OverdueAsync(ct))
        {
            var key = $"gate|{g.IntentId}|{g.Stage}|{g.OpenedAt}";   // פעם אחת לכל פתיחה של שער
            if (sent.ContainsKey(key)) continue;
            await _notify.SendAsync(
                $"⏸ {g.Title} מחכה לאישור {g.Hours:0} שעות",
                $"שלב {g.StageName} מחכה לאישור מאז {g.OpenedAt}. מאשר/ת: {g.Approver}.",
                new[] { g.ApproverEmail, g.TeamLeadEmail }.Concat(_o.CoeEmails).Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!), ct);
            sent[key] = AidlcParser.Iso(Now);
            changed = true;
        }
        if (changed) await _store.SaveSettingsAsync("notified", Trim(sent, 2000), ct);
    }

    private async Task HealthAlertsAsync(CancellationToken ct)
    {
        var sent = await _store.GetSettingsAsync("notified", ct) ?? new JsonObject();
        var changed = false;
        foreach (var (name, c) in _health.Snapshot())
        {
            if (c.Status != "error" || c.ErrorSince is null) continue;
            var since = AidlcParser.ParseTime(c.ErrorSince)!.Value;
            if (Now - since < _o.HealthAlertMinutes * 60_000L) continue;
            var key = $"health|{name}|{c.ErrorSince}";
            if (sent.ContainsKey(key)) continue;
            await _notify.SendAsync($"תקלה במפעל הקסם: {name}", $"הרכיב {name} בתקלה מאז {c.ErrorSince}. {c.Message}", _o.CoeEmails, ct);
            sent[key] = AidlcParser.Iso(Now);
            changed = true;
        }
        if (changed) await _store.SaveSettingsAsync("notified", Trim(sent, 2000), ct);
    }

    /// <summary>תמונת מצב אחת ליום, לגרף המגמה בתמונת ההנהלה.</summary>
    private async Task SnapshotTrendAsync(CancellationToken ct)
    {
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var trends = await _store.GetSettingsAsync("trends", ct) ?? new JsonObject { ["points"] = new JsonArray() };
        var points = trends["points"] as JsonArray ?? new JsonArray();
        if (points.Any(p => p?["date"]?.GetValue<string>() == today)) return;

        var data = await _store.GetPortalDataAsync(ct);
        var now = Now; var month = now - 30L * 86_400_000;
        var running = data.Intents.Where(i => i.Running).ToList();
        var done = data.Intents.Where(i => !i.Running && i.CompletedAt is not null && AidlcParser.ParseTime(i.CompletedAt) >= month && i.StartedAt is not null).ToList();
        double? avgT2m = done.Count == 0 ? null : done.Average(i => (AidlcParser.ParseTime(i.CompletedAt)!.Value - AidlcParser.ParseTime(i.StartedAt)!.Value) / 86_400_000.0);
        var timed = running.Concat(done).Where(i => i.HasAudit && i.Time.LeadMs > 0).ToList();
        double? waitPct = timed.Count == 0 ? null : 100.0 * timed.Sum(i => i.Time.WaitMs) / timed.Sum(i => i.Time.LeadMs!.Value);
        points.Add(new JsonObject
        {
            ["date"] = today,
            ["running"] = running.Count,
            ["waiting"] = running.Count(i => i.Waiting is not null),
            ["deployed30"] = done.Count,
            ["avgT2mDays"] = avgT2m is null ? null : JsonValue.Create(Math.Round(avgT2m.Value, 1)),
            ["waitPct"] = waitPct is null ? null : JsonValue.Create(Math.Round(waitPct.Value, 1)),
        });
        while (points.Count > 800) points.RemoveAt(0);
        trends["points"] = points.DeepClone();
        await _store.SaveSettingsAsync("trends", (JsonObject)trends.DeepClone(), ct);
    }

    private static JsonObject Trim(JsonObject o, int keep)
    {
        if (o.Count <= keep) return o;
        var copy = new JsonObject();
        foreach (var kv in o.OrderByDescending(kv => kv.Value?.GetValue<string>()).Take(keep)) copy[kv.Key] = kv.Value?.DeepClone();
        return copy;
    }
}
