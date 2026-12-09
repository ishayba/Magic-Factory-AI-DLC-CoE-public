// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// בקרות אבטחה רוחביות (ממצאי בדיקת החדירה, דצמבר 2026):
//   SEC-03 כותרות אבטחה: CSP, frame-ancestors, HSTS, Permissions-Policy
//   SEC-02 הגנת CSRF: כל בקשה שמשנה מצב ב-/api וב-/lomda/api חייבת לשאת X-Aidlc-Client
using System.Text.RegularExpressions;

namespace AidlcSync.Security;

public sealed class SecurityOptions
{
    /// <summary>מקורות נוספים שמותר להם להטמיע את הפורטל ב-iframe, למשל https://corp.sharepoint.com</summary>
    public List<string> FrameAncestors { get; set; } = new();
    public bool Hsts { get; set; } = true;
}

public static class SecurityMiddleware
{
    public const string ClientHeader = "X-Aidlc-Client";

    public static IApplicationBuilder UseAidlcSecurity(this IApplicationBuilder app, SecurityOptions o, bool entra)
    {
        var ancestors = string.Join(' ', new[] { "'self'" }.Concat(o.FrameAncestors.Where(a => Regex.IsMatch(a, @"^https://[a-z0-9.\-]+(:\d+)?$", RegexOptions.IgnoreCase))));
        var formAction = entra ? "'self' https://login.microsoftonline.com" : "'self'";
        // סקריפטים וסגנונות inline נדרשים כי הפורטל והלומדה הם קובץ HTML אחד (סיכון שארי, ראו דוח הבדיקה)
        var csp = $"default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; " +
                  $"connect-src 'self'; object-src 'none'; base-uri 'none'; form-action {formAction}; frame-ancestors {ancestors}";

        return app.Use(async (ctx, next) =>
        {
            var h = ctx.Response.Headers;
            h["Content-Security-Policy"] = csp;
            h["X-Content-Type-Options"] = "nosniff";
            h["Referrer-Policy"] = "same-origin";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            if (o.FrameAncestors.Count == 0) h["X-Frame-Options"] = "SAMEORIGIN";
            if (o.Hsts && ctx.Request.IsHttps) h["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";

            // CSRF: דפדפן לא שולח כותרת מותאמת בבקשה חוצת-אתרים בלי preflight, ו-CORS לא פתוח
            var path = ctx.Request.Path;
            var unsafeMethod = !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !HttpMethods.IsOptions(ctx.Request.Method);
            var protectedPath = (path.StartsWithSegments("/api") || path.StartsWithSegments("/lomda/api")) && !path.StartsWithSegments("/api/webhooks");
            if (unsafeMethod && protectedPath && ctx.Request.Headers[ClientHeader] != "1")
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { error = $"חסרה הכותרת {ClientHeader}" });
                return;
            }
            await next();
        });
    }

    /// <summary>SEC-01: מונע הפניה פתוחה. רק נתיב מקומי, לא "//host" ולא "/\host".</summary>
    public static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\")
        && Uri.TryCreate(returnUrl, UriKind.Relative, out _) ? returnUrl : "/";
}
