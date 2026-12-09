// Unified Portal AI-DLC · AidlcSync
//
// העברה אחד-לאחד של parseState / parseAudit / buildIntent מהפורטל (aidlc-production-line.html).
// כל שינוי כאן חייב להשאיר את בדיקת ה-golden ירוקה.
using System.Globalization;
using System.Text.RegularExpressions;
using AidlcSync.Model;

namespace AidlcSync.Parsing;

public sealed record StageDef(string Num, string Slug, string Name, int Phase, bool Always);

public static class AidlcCatalog
{
    public static readonly (string Key, string Name)[] Phases =
    {
        ("INITIALIZATION", "Initialization"), ("IDEATION", "Ideation"), ("INCEPTION", "Inception"),
        ("CONSTRUCTION", "Construction"), ("OPERATION", "Operation"),
    };

    public static readonly StageDef[] Stages =
    {
        new("0.1","workspace-scaffold","Workspace Scaffold",0,true), new("0.2","workspace-detection","Workspace Detection",0,true), new("0.3","state-init","State Initialization",0,true),
        new("1.1","intent-capture","Intent Capture & Framing",1,true), new("1.2","market-research","Market Research",1,false), new("1.3","feasibility","Feasibility & Constraints",1,false),
        new("1.4","scope-definition","Scope Definition",1,true), new("1.5","team-formation","Team Formation",1,false), new("1.6","rough-mockups","Rough Mockups",1,false), new("1.7","approval-handoff","Approval & Handoff",1,true),
        new("2.1","reverse-engineering","Reverse Engineering",2,false), new("2.2","practices-discovery","Practices Discovery",2,false), new("2.3","requirements-analysis","Requirements Analysis",2,true),
        new("2.4","user-stories","User Stories",2,false), new("2.5","refined-mockups","Refined Mockups",2,false), new("2.6","domain-design","Domain Design",2,false),
        new("2.7","units-generation","Units Generation",2,true), new("2.8","contract-design","Contract Design",2,false), new("2.9","delivery-planning","Delivery Planning",2,true),
        new("3.1","functional-design","Functional Design",3,false), new("3.2","nfr-requirements","NFR Requirements",3,false), new("3.3","nfr-design","NFR Design",3,false),
        new("3.4","infrastructure-design","Infrastructure Design",3,false), new("3.5","code-generation","Code Generation",3,true), new("3.6","build-and-test","Build and Test",3,true), new("3.7","ci-pipeline","CI Pipeline",3,false),
        new("4.1","deployment-pipeline","Deployment Pipeline",4,false), new("4.2","environment-provisioning","Environment Provisioning",4,false), new("4.3","deployment-execution","Deployment Execution",4,false),
        new("4.4","observability-setup","Observability Setup",4,false), new("4.5","incident-response","Incident Response",4,false), new("4.6","performance-validation","Performance Validation",4,false),
        new("4.7","feedback-optimization","Feedback & Optimization",4,false),
    };

    public static readonly Dictionary<string, StageDef> BySlug = Stages.ToDictionary(s => s.Slug);
}

/// <summary>ערך שדה, עם מקור אופציונלי: "off (from scope mvp)".</summary>
public sealed record FieldValue(string Value, string? Source);

/// <summary>מילון ששומר סדר הכנסה, כמו אובייקט ב-JavaScript. pick() תלוי בסדר הזה.</summary>
public sealed class OrderedFields
{
    private readonly List<KeyValuePair<string, FieldValue>> _items = new();
    public void Set(string key, FieldValue value)
    {
        var i = _items.FindIndex(kv => kv.Key == key);
        if (i >= 0) _items[i] = new(key, value); else _items.Add(new(key, value));
    }
    public FieldValue? Pick(params Regex[] patterns)
    {
        foreach (var p in patterns)
            foreach (var kv in _items)
                if (p.IsMatch(kv.Key)) return kv.Value;
        return null;
    }
}

public sealed record StateStage(string Phase, string Box, string Slug, string Plan);
public sealed record ParsedState(Dictionary<string, OrderedFields> Sections, List<StateStage> Stages);
public sealed record AuditEvent(long T, Dictionary<string, string> Fields)
{
    public string? Get(string k) => Fields.TryGetValue(k, out var v) ? v : null;
    public string Event => Get("Event") ?? "";
    public string? Stage => string.IsNullOrEmpty(Get("Stage")) ? null : Get("Stage");
    public string? Phase => string.IsNullOrEmpty(Get("Phase")) ? null : Get("Phase");
}

public static class AidlcParser
{
    private static readonly Regex RxSection = new(@"^##\s+(.+?)\s*$", RegexOptions.Compiled);
    private static readonly Regex RxPhase = new(@"^###\s+(\w+)\s+PHASE\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RxField = new(@"^\s*-\s+\*\*(.+?)\*\*\s*:\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex RxStage = new(@"^\s*-\s+\[( |-|\?|R|x|X|S)\]\s+([a-z0-9-]+)\s*(?:[—–-]+\s*(EXECUTE|SKIP))?", RegexOptions.Compiled);
    private static readonly Regex RxSource = new(@"^(.*?)\s*\(((?:from|set by)\s.+)\)\s*$", RegexOptions.Compiled);
    private static readonly Regex RxAuditHead = new(@"^##\s", RegexOptions.Compiled);
    private static readonly Regex RxAuditSep = new(@"^---\s*$", RegexOptions.Compiled);
    private static readonly Regex RxAuditField = new(@"^\*\*(.+?)\*\*\s*:\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex RxLines = new(@"\r?\n", RegexOptions.Compiled);

    private static Regex I(string p) => new(p, RegexOptions.IgnoreCase);

    public static ParsedState ParseState(string md)
    {
        var sections = new Dictionary<string, OrderedFields>();
        var stages = new List<StateStage>();
        string sec = "", ph = "";
        foreach (var raw in RxLines.Split(md))
        {
            var line = raw.TrimEnd();
            Match m;
            if ((m = RxSection.Match(line)).Success) { sec = m.Groups[1].Value; if (!sections.ContainsKey(sec)) sections[sec] = new(); continue; }
            if ((m = RxPhase.Match(line)).Success) { ph = m.Groups[1].Value.ToUpperInvariant(); continue; }
            if (sec == "Stage Progress" && (m = RxStage.Match(line)).Success)
            {
                var box = m.Groups[1].Value == "X" ? "x" : m.Groups[1].Value;
                var plan = m.Groups[3].Success ? m.Groups[3].Value.ToUpperInvariant() : "EXECUTE";
                stages.Add(new(ph, box, m.Groups[2].Value, plan));
                continue;
            }
            if (sec != "" && (m = RxField.Match(line)).Success)
            {
                var v = m.Groups[2].Value;
                var s = RxSource.Match(v);
                sections[sec].Set(m.Groups[1].Value.Trim(), s.Success ? new FieldValue(s.Groups[1].Value.Trim(), s.Groups[2].Value.Trim()) : new FieldValue(v.Trim(), null));
            }
        }
        return new(sections, stages);
    }

    public static List<AuditEvent> ParseAudit(string md)
    {
        var evs = new List<AuditEvent>();
        Dictionary<string, string>? cur = null;
        void Flush()
        {
            if (cur is not null && cur.TryGetValue("Timestamp", out var ts) && ts != "" && cur.TryGetValue("Event", out var ev) && ev != "")
            {
                var t = ParseTime(ts);
                if (t is not null) evs.Add(new(t.Value, cur));
            }
            cur = null;
        }
        foreach (var raw in RxLines.Split(md))
        {
            if (RxAuditHead.IsMatch(raw)) { Flush(); cur = new(); continue; }
            if (RxAuditSep.IsMatch(raw)) { Flush(); continue; }
            var m = RxAuditField.Match(raw.Trim());
            if (m.Success) { cur ??= new(); cur[m.Groups[1].Value.Trim()] = m.Groups[2].Value.Trim(); }
        }
        Flush();
        return evs;
    }

    public static long? ParseTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? d.ToUnixTimeMilliseconds() : null;
    }

    /// <summary>כמו toISOString() בלי אלפיות שנייה.</summary>
    public static string? Iso(long? t) =>
        t is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(t.Value).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public static string TitleFromLabel(string label)
    {
        var s = Regex.Replace(label, @"^\d{6}-", "");
        return string.Join('-', s.Split('-').Select(w =>
            w.Length <= 3 && Regex.IsMatch(w, "^(api|ui|ux|crm|hr|ci|db)$", RegexOptions.IgnoreCase) ? w.ToUpperInvariant()
            : w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private sealed class StageTimes { public long? Start, End, OpenAt; public int Rej; public long Waits; }

    private sealed class Row
    {
        public required StateStage S; public required StageDef Def;
        public long? Start, End, OpenAt; public int Rej; public long Waited;
        public string Box => S.Box; public string Plan => S.Plan; public string Slug => S.Slug;
    }

    public static IntentRecord BuildIntent(string id, string repo, string space, string label, string stateMd,
        IEnumerable<string> auditMds, long now, OrgEntry? org)
    {
        var st = ParseState(stateMd);
        OrderedFields Sec(string n) => st.Sections.TryGetValue(n, out var f) ? f : new();
        var cs = Sec("Current Status"); var pi = Sec("Project Information"); var sc = Sec("Scope Configuration");
        var rt = Sec("Runtime State"); var pp = Sec("Phase Progress");
        var events = auditMds.SelectMany(ParseAudit).OrderBy(e => e.T).ToList();
        var hasAudit = events.Count > 0;
        static string? Val(FieldValue? f) => f?.Value;

        var rows = st.Stages.Select(r => new Row
        {
            S = r,
            Def = AidlcCatalog.BySlug.TryGetValue(r.Slug, out var d) ? d
                : new StageDef("?", r.Slug, r.Slug, Array.FindIndex(AidlcCatalog.Phases, p => p.Key == r.Phase), false),
        }).ToList();

        // זמני שלבים
        var T = new Dictionary<string, StageTimes>();
        foreach (var e in events)
        {
            var s = e.Stage; if (s is null) continue;
            if (!T.TryGetValue(s, out var o)) T[s] = o = new StageTimes();
            if (e.Event == "STAGE_STARTED" && o.Start is null) o.Start = e.T;
            if (e.Event == "STAGE_AWAITING_APPROVAL") o.OpenAt = e.T;
            if (e.Event is "GATE_APPROVED" or "GATE_REJECTED")
            {
                if (o.OpenAt is not null) { o.Waits += e.T - o.OpenAt.Value; o.OpenAt = null; }
                if (e.Event == "GATE_REJECTED") o.Rej++;
            }
            if (e.Event == "STAGE_COMPLETED") o.End = e.T;
        }
        foreach (var r in rows)
        {
            if (T.TryGetValue(r.Slug, out var o))
            {
                r.Start = o.Start; r.End = o.End; r.Rej = o.Rej; r.Waited = o.Waits;
                r.OpenAt = r.Box == "?" && o.OpenAt is not null ? o.OpenAt : null;
            }
        }

        // זמני פאזות
        var phaseEv = new Dictionary<string, StageTimes>();
        foreach (var e in events)
        {
            var k = (e.Phase ?? "").ToUpperInvariant(); if (k == "") continue;
            if (!phaseEv.TryGetValue(k, out var o)) phaseEv[k] = o = new StageTimes();
            if (e.Event == "PHASE_STARTED" && o.Start is null) o.Start = e.T;
            if (e.Event is "PHASE_VERIFIED" or "PHASE_COMPLETED") o.End = e.T;
        }
        var completedEv = events.LastOrDefault(e => e.Event == "WORKFLOW_COMPLETED");
        var startedEv = events.FirstOrDefault(e => e.Event == "WORKFLOW_STARTED");
        var status = Val(cs.Pick(I("^status$")));
        if (string.IsNullOrEmpty(status)) status = "Running";
        var exec = rows.Where(r => r.Plan == "EXECUTE").ToList();
        if (completedEv is not null || (exec.Count > 0 && exec.All(r => r.Box is "x" or "S"))) status = "Completed";
        var lastUpdated = ParseTime(Val(cs.Pick(I("last updated")))) ?? (hasAudit ? events[^1].T : null);
        var startedAt = startedEv?.T ?? ParseTime(Val(pi.Pick(I("start")))) ?? rows.FirstOrDefault(r => r.Start is not null)?.Start;
        var completedAt = completedEv?.T ?? (status == "Completed" ? lastUpdated : null);

        var phases = new List<PhaseRecord>();
        for (var i = 0; i < AidlcCatalog.Phases.Length; i++)
        {
            var P = AidlcCatalog.Phases[i];
            var planned = rows.Where(r => r.Def.Phase == i && r.Plan == "EXECUTE").ToList();
            var state = Val(pp.Pick(new Regex("^" + Regex.Escape(P.Name) + "$", RegexOptions.IgnoreCase)));
            if (string.IsNullOrEmpty(state))
            {
                if (planned.Count == 0) state = "Skipped";
                else if (planned.All(r => r.Box is "x" or "S")) state = "Verified";
                else if (planned.Any(r => r.Box != " ")) state = "Active";
                else state = "Pending";
            }
            if (status == "Completed" && state == "Active") state = "Verified";
            var pe = phaseEv.TryGetValue(P.Key, out var peFound) ? peFound : new StageTimes();
            var minStart = planned.Where(r => r.Start is not null).Select(r => r.Start!.Value).DefaultIfEmpty(long.MaxValue).Min();
            // JavaScript: Math.min(...planned.map(r=>r.start||Infinity)) – שלב בלי התחלה הופך את המינימום ל-Infinity רק אם כולם בלי
            long? start = pe.Start ?? (minStart == long.MaxValue ? (long?)null : minStart);
            long? end = pe.End;
            if (end is null && state == "Verified")
            {
                var maxEnd = planned.Where(r => r.End is not null).Select(r => r.End!.Value).DefaultIfEmpty(long.MinValue).Max();
                end = maxEnd == long.MinValue ? (long?)null : maxEnd;
            }
            var kind = state switch { "Verified" => "done", "Active" => "active", "Pending" => "pending", "Skipped" => "skip", _ => "pending" };
            if (kind == "active" && planned.Any(r => r.Box == "?")) kind = "wait";
            else if (kind == "active" && planned.Any(r => r.Box == "R")) kind = "rev";
            phases.Add(new(P.Name, state, kind, Iso(start), Iso(end), planned.Count(r => r.Box == "x"), planned.Count));
        }

        var lifecycle = (Val(cs.Pick(I("lifecycle phase"))) ?? "").ToUpperInvariant();
        var waiting = rows.FirstOrDefault(r => r.Box == "?");

        // מקטעי זמן
        var segs = new List<(string stage, string kind, long start, long end, bool open, string? result)>();
        var openOrder = new List<string>();
        var openS = new Dictionary<string, (long? work, long? wait)>();  // סדר ההכנסה נשמר ב-openOrder
        foreach (var e in events)
        {
            var sl = e.Stage; if (sl is null) continue;
            if (!openS.ContainsKey(sl)) { openS[sl] = (null, null); openOrder.Add(sl); }
            var c = openS[sl];
            switch (e.Event)
            {
                case "STAGE_STARTED": case "STAGE_REVISING": c.work = e.T; break;
                case "STAGE_AWAITING_APPROVAL":
                    if (c.work is not null) { segs.Add((sl, "agent", c.work.Value, e.T, false, null)); c.work = null; }
                    c.wait = e.T; break;
                case "GATE_APPROVED": case "GATE_REJECTED":
                    if (c.wait is not null) { segs.Add((sl, "wait", c.wait.Value, e.T, false, e.Event == "GATE_APPROVED" ? "approved" : "rejected")); c.wait = null; }
                    break;
                case "STAGE_COMPLETED":
                    if (c.work is not null) { segs.Add((sl, "agent", c.work.Value, e.T, false, null)); c.work = null; }
                    break;
            }
            openS[sl] = c;
        }
        foreach (var sl in openOrder)
        {
            var c = openS[sl];
            if (c.work is not null && completedAt is null) segs.Add((sl, "agent", c.work.Value, now, true, null));
            if (c.wait is not null && completedAt is null) segs.Add((sl, "wait", c.wait.Value, now, true, "pending"));
        }
        segs = segs.OrderBy(x => x.start).ToList();
        long Sum(string k) => segs.Where(x => x.kind == k).Sum(x => x.end - x.start);
        var time = new TimeRecord(Sum("agent"), Sum("wait"), segs.Count(x => x.kind == "wait"), segs.Count(x => x.result == "rejected"),
            startedAt is null ? null : (completedAt ?? now) - startedAt.Value);

        var guard = sc.Pick(I("guard policy"), I("change control"));
        string Nz(string? s) => string.IsNullOrEmpty(s) ? "—" : s;
        string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

        return new IntentRecord(
            id, repo, space, label, org?.Title ?? TitleFromLabel(label),
            new OrgInfo(org?.Team ?? "לא ממופה", org?.Unit ?? "לא ממופה", org?.Approver ?? "לא ממופה"),
            status, status != "Completed" && !Regex.IsMatch(status, "park|archiv", RegexOptions.IgnoreCase),
            NullIfEmpty(lifecycle), NullIfEmpty(Val(cs.Pick(I("current stage")))), NullIfEmpty(Val(cs.Pick(I("next stage")))),
            Nz(NullIfEmpty(Val(pi.Pick(I("^scope$")))) ?? Val(sc.Pick(I("^scope$")))),
            Nz(Val(pi.Pick(I("^project type$"), I("^type$")))),
            guard is null ? null : new GuardPolicy(guard.Value, guard.Source),
            NullIfEmpty(Val(rt.Pick(I("autonomy")))),
            Iso(startedAt), Iso(completedAt), Iso(lastUpdated), hasAudit,
            new Progress(exec.Count(r => r.Box == "x"), exec.Count),
            waiting is null ? null : new Waiting(waiting.Slug, Iso(waiting.OpenAt)),
            phases,
            rows.Select(r => new StageRecord(r.Def.Num, r.Slug, r.S.Phase, r.Box, r.Plan, Iso(r.Start), Iso(r.End), r.Rej, r.Waited, Iso(r.OpenAt))).ToList(),
            segs.Select(x => new SegmentRecord(x.stage, x.kind, Iso(x.start)!, x.open ? null : Iso(x.end), x.open, x.result)).ToList(),
            time);
    }
}
