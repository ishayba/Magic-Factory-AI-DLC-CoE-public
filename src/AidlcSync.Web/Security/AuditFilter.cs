// פורטל "מפעל הקסם" AI-DLC CoE · AidlcSync
//
// SEC-09 – צמצום מידע (תקנות הגנת הפרטיות, ISO 27001 A.8.10/A.8.11):
// קובצי audit עשויים להכיל טקסט חופשי (הנמקות, שמות מאשרים, קטעי קוד או פרומפטים).
// הפורטל צריך רק ארבעה שדות, ולכן רק הם יוצאים מהשרת.
using System.Text;
using System.Text.RegularExpressions;

namespace AidlcSync.Security;

public static class AuditFilter
{
    static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase) { "Timestamp", "Event", "Stage", "Phase" };
    static readonly Regex Field = new(@"^\*\*(.+?)\*\*\s*:\s*(.*)$", RegexOptions.Compiled);
    static readonly Regex Token = new(@"^[A-Za-z0-9_\-:.+TZ ]{0,80}$", RegexOptions.Compiled);

    public static string Minimize(string path, string text)
    {
        if (!path.Replace('\\', '/').Contains("/audit/", StringComparison.OrdinalIgnoreCase)) return text;   // aidlc-state.md עובר כמו שהוא
        var sb = new StringBuilder(text.Length / 2);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("## ")) { sb.Append("## ").Append(Clean(line[3..])).Append('\n'); continue; }
            if (Regex.IsMatch(line, @"^---\s*$")) { sb.Append("---\n"); continue; }
            var m = Field.Match(line.Trim());
            if (m.Success && Allowed.Contains(m.Groups[1].Value.Trim()))
                sb.Append("**").Append(m.Groups[1].Value.Trim()).Append("**: ").Append(Clean(m.Groups[2].Value)).Append('\n');
        }
        return sb.ToString();
    }

    static string Clean(string v) { v = v.Trim(); return Token.IsMatch(v) ? v : ""; }
}
