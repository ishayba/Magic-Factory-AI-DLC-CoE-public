// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// הזדהות להרצה מקומית בלבד (Security:Mode = "Dev"), ורק כש-ASPNETCORE_ENVIRONMENT = Development.
// כל מי שפונה מזוהה כ-"dev" ומקבל את תפקיד המנהל, כדי שאפשר יהיה לבדוק את מסך הניהול בלי Entra ID.
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AidlcSync.Security;

public sealed class DevAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public new const string Scheme = "Dev";
    public static string AdminRole = "AidlcPortal.Admin";

    public DevAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e) : base(o, l, e) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // רק מהמחשב עצמו: גם אם השרת הוגדר בטעות כ-Development, גישה מרחוק לא מקבלת הרשאות
        var ip = Context.Connection.RemoteIpAddress;
        if (ip is null || !System.Net.IPAddress.IsLoopback(ip)) return Task.FromResult(AuthenticateResult.NoResult());
        var id = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "dev (מקומי)"), new Claim("name", "dev (מקומי)"), new Claim(ClaimTypes.Role, AdminRole) }, Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(id), Scheme)));
    }
}

/// <summary>
/// Security:Mode = "None": בלי הזדהות בכלל. לסביבת הדגמה עם נתוני דוגמה או קוד ציבורי בלבד (למשל AWS בשלב א').
/// צפייה פתוחה רק אם Security:AnonymousAccess = true; מסך הניהול חסום תמיד (אין משתמש מזוהה), והבקשות אליו מקבלות 401.
/// </summary>
public sealed class NoAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "None";
    public NoAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e) : base(o, l, e) { }
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
}
