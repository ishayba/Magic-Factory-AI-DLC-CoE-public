// Unified Portal AI-DLC · AidlcSync
using System.Text.Json.Serialization;

namespace AidlcSync.Model;

/// <summary>המסמך המאוחד שהפורטל קורא. אותו מבנה בספק JSON ובספק Mongo.</summary>
public sealed record PortalData(int SchemaVersion, string AsOf, string Source, IReadOnlyList<IntentRecord> Intents);

public sealed record OrgInfo(string Team, string Unit, string Approver);

public sealed record GuardPolicy(
    string Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source);

public sealed record Progress(int Done, int Planned);

public sealed record Waiting(string Stage, string? GateOpenedAt);

public sealed record PhaseRecord(string Name, string State, string Display, string? StartedAt, string? EndedAt, int Done, int Planned);

public sealed record StageRecord(string Num, string Slug, string Phase, string Box, string Plan,
    string? StartedAt, string? CompletedAt, int Rejections, long WaitedMs, string? GateOpenedAt);

public sealed record SegmentRecord(string Stage, string Kind, string Start, string? End, bool Open, string? Result);

public sealed record TimeRecord(long AgentMs, long WaitMs, int Gates, int Rejections, long? LeadMs);

/// <summary>רשומה אחת לכל intent. השדות והסדר תואמים ל-fixtures/expected/portal-data.json.</summary>
public sealed record IntentRecord(
    string Id, string Repo, string Space, string Label, string Title, OrgInfo Org,
    string Status, bool Running, string? LifecyclePhase, string? CurrentStage, string? NextStage,
    string Scope, string ProjectType, GuardPolicy? GuardPolicy, string? Autonomy,
    string? StartedAt, string? CompletedAt, string? LastUpdated, bool HasAudit,
    Progress Progress, Waiting? Waiting,
    IReadOnlyList<PhaseRecord> Phases, IReadOnlyList<StageRecord> Stages,
    IReadOnlyList<SegmentRecord> Segments, TimeRecord Time);

/// <summary>קובץ מקורי (state או audit), עם ה-objectId שלו ב-Git כדי לזהות שינוי.</summary>
public sealed record RawFile(string Path, string ObjectId, string Text);

/// <summary>המצב האחרון של ריפו אחד: ה-commit שנקרא, והקבצים שנמצאו בו.</summary>
public sealed record RepoSnapshot(string RepoKey, string RepoName, string? Head, string SyncedAt, IReadOnlyList<RawFile> Files, IReadOnlyList<string> IntentIds);

public sealed record SyncLogEntry(string At, string Trigger, string RepoKey, string? Head, int IntentsUpdated, int FilesFetched, IReadOnlyList<string> Errors);
