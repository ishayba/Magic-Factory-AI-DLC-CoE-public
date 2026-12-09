// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync – סנכרון התקדמות הלומדה
//
// הלומדה יושבת ב-wwwroot/lomda/index.html (קובץ עצמאי) ופונה לנתיב היחסי api/,
// כלומר ל-/lomda/api/... כאן. ההתקדמות נשמרת באותו אחסון של הפורטל (JSON או Mongo),
// במפתח "lomda/" + SHA-256 של שם המשתמש, כך שהמפתח עצמו לא חושף את הזהות.
using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AidlcSync.Parsing;
using AidlcSync.Storage;

namespace AidlcSync.Lomda;

public static class LomdaEndpoints
{
    const int MaxStateBytes = 64 * 1024;
    static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    static string? UserId(ClaimsPrincipal u) =>
        u.Identity?.IsAuthenticated == true ? (u.FindFirst("preferred_username")?.Value ?? u.Identity!.Name)?.Trim() : null;

    static string Key(string user) =>
        "lomda/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.ToLowerInvariant()))).ToLowerInvariant();

    public static void MapLomda(this WebApplication app, string adminPolicy)
    {
        var g = app.MapGroup("/lomda/api").RequireAuthorization(p => p.RequireAuthenticatedUser());
        g.AddEndpointFilter(async (ctx, next) => { ctx.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(ctx); });

        g.MapGet("/me", (ClaimsPrincipal u) => Results.Ok(new { user = u.FindFirst("name")?.Value ?? UserId(u) }));

        g.MapGet("/progress", async (ClaimsPrincipal u, IIntentStore store, CancellationToken ct) =>
        {
            var id = UserId(u); if (id is null) return Results.Unauthorized();
            var rec = await store.GetSettingsAsync(Key(id), ct);
            return rec is null ? Results.NoContent() : Results.Ok(Public(rec));
        });

        g.MapPut("/progress", async (ClaimsPrincipal u, HttpRequest req, IIntentStore store, CancellationToken ct) =>
        {
            var id = UserId(u); if (id is null) return Results.Unauthorized();
            if (req.ContentLength > MaxStateBytes * 2) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            JsonObject body;
            try { body = (await JsonNode.ParseAsync(req.Body, cancellationToken: ct)) as JsonObject ?? throw new FormatException(); }
            catch { return Results.BadRequest(new { error = "גוף הבקשה אינו JSON תקין" }); }
            if (body["state"] is not JsonObject state) return Results.BadRequest(new { error = "state חסר" });
            if (Encoding.UTF8.GetByteCount(state.ToJsonString()) > MaxStateBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var baseRev = body["baseRevision"] is JsonValue bv && bv.TryGetValue<long>(out var b) ? b : 0;

            var key = Key(id);
            var gate = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            try
            {
                var cur = await store.GetSettingsAsync(key, ct);
                var curRev = cur?["revision"]?.GetValue<long>() ?? 0;
                if (cur is not null && baseRev != curRev) return Results.Conflict(Public(cur));   // מכשיר אחר שמר בינתיים
                var s = body["summary"] as JsonObject;
                var rec = new JsonObject
                {
                    ["user"] = id,
                    ["revision"] = curRev + 1,
                    ["updatedAt"] = AidlcParser.Iso(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                    ["state"] = state.DeepClone(),
                    ["summary"] = new JsonObject
                    {
                        ["persona"] = Str(s?["persona"], 40), ["name"] = Str(s?["name"], 120),
                        ["done"] = Int(s?["done"]), ["total"] = Int(s?["total"]),
                        ["finished"] = s?["finished"] is JsonValue f && f.TryGetValue<bool>(out var fin) && fin,
                    },
                };
                await store.SaveSettingsAsync(key, rec, ct);
                return Results.Ok(Public(rec));
            }
            finally { gate.Release(); }
        }).RequireRateLimiting("lomda");

        // דוח הסמכה למנהלי CoE (CSV, נפתח באקסל). זה הקישור "דוח ההסמכה" במסך הניהול
        g.MapGet("/report", async (IIntentStore store, CancellationToken ct) =>
        {
            var rows = await store.ListSettingsAsync("lomda/", ct);
            var sb = new StringBuilder("﻿משתמש,שם בתעודה,תפקיד,שלבים שהושלמו,מתוך,סיים,עודכן\r\n");
            foreach (var (_, v) in rows.OrderBy(r => r.Value["user"]?.GetValue<string>()))
            {
                var s = v["summary"];
                sb.Append(string.Join(',', Csv(v["user"]), Csv(s?["name"]), Csv(s?["persona"]), Int(s?["done"]), Int(s?["total"]),
                    s?["finished"]?.GetValue<bool>() == true ? "כן" : "לא", Csv(v["updatedAt"]))).Append("\r\n");
            }
            return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"aidlc-lomda-report-{DateTime.UtcNow:yyyy-MM-dd}.csv");
        }).RequireAuthorization(adminPolicy);
    }

    static JsonObject Public(JsonObject rec) => new() { ["revision"] = rec["revision"]?.DeepClone(), ["state"] = rec["state"]?.DeepClone(), ["updatedAt"] = rec["updatedAt"]?.DeepClone() };
    static string? Str(JsonNode? n, int max) => n is JsonValue v && v.TryGetValue<string>(out var s) ? (s.Length > max ? s[..max] : s) : null;
    static int Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? Math.Clamp(i, 0, 10000) : 0;

    /// <summary>SEC-05: מנטרל נוסחאות (CSV/Formula injection) – ערך שמתחיל ב-= + - @ טאב או CR מקבל גרש בהתחלה</summary>
    public static string Csv(JsonNode? n)
    {
        var s = n is JsonValue v && v.TryGetValue<string>(out var x) ? x : n?.ToString() ?? "";
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
