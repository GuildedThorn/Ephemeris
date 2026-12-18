using System.ComponentModel.DataAnnotations;

namespace Ephemeris.Models;

public enum ProjectStatus
{
    Idea,
    Active,
    Paused,
    Blocked,
    Complete,
    Archived,
}

public enum ProjectHealth
{
    Unknown,
    OnTrack,
    AtRisk,
    Blocked,
    Stale,
}

public enum WorkItemKind
{
    Goal,
    Milestone,
    Task,
    Decision,
    Risk,
    Blocker,
    Artifact,
}

public enum WorkItemStatus
{
    Proposed,
    Planned,
    Ready,
    InProgress,
    Blocked,
    Done,
    Dropped,
}

public enum RelationshipKind
{
    DependsOn,
    Blocks,
    Supports,
    RelatesTo,
    EvidenceFor,
    Supersedes,
}

public enum EvidenceKind
{
    Note,
    Improvement,
    Commit,
    Branch,
    WorkingTree,
    Issue,
    PullRequest,
    CiRun,
    TestResult,
    Decision,
    AgentRun,
    Manual,
}

public enum ProposalKind
{
    Plan,
    Reconcile,
    MarkdownWrite,
    PulseLog,
}

public enum ProposalStatus
{
    Pending,
    Accepted,
    Rejected,
    Stale,
    Failed,
}

public enum PulseEnergy
{
    Low,
    Medium,
    High,
}

public enum PulseMode
{
    Balanced,
    QuickWins,
    DeepWork,
    Unblock,
    Ship,
}

public enum PulseSessionStatus
{
    Preparing,
    Active,
    Paused,
    Completing,
    Completed,
    Abandoned,
}

public enum PulseOutcome
{
    Completed,
    Partial,
    Blocked,
    Pivoted,
    Abandoned,
}

public enum PulseEntryKind
{
    System,
    Note,
    Progress,
    Evidence,
    Blocker,
    Decision,
}

public sealed record ProjectRecord
{
    public required string Id { get; init; }
    public required string Slug { get; init; }
    public required string Name { get; init; }
    public string Summary { get; init; } = string.Empty;
    public ProjectStatus Status { get; init; } = ProjectStatus.Active;
    public ProjectHealth Health { get; init; } = ProjectHealth.Unknown;
    public string? PrimarySourcePath { get; init; }
    public string? RepositoryPath { get; init; }
    public string? RepositoryUrl { get; init; }
    public string? Branch { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public DateTimeOffset? LastActivityAt { get; init; }
}

public sealed record WorkItemRecord
{
    public required string Id { get; init; }
    public required string ProjectId { get; init; }
    public string? ParentId { get; init; }
    public WorkItemKind Kind { get; init; }
    public required string Title { get; init; }
    public string Description { get; init; } = string.Empty;
    public WorkItemStatus Status { get; init; } = WorkItemStatus.Ready;
    public int Priority { get; init; } = 2;
    public int Progress { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public string? SourceUri { get; init; }
    public int? SourceLine { get; init; }
    public string? SourceKey { get; init; }
    public string Origin { get; init; } = "manual";
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record RelationshipRecord
{
    public required string Id { get; init; }
    public required string ProjectId { get; init; }
    public required string FromId { get; init; }
    public required string ToId { get; init; }
    public RelationshipKind Kind { get; init; }
    public string Summary { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record EvidenceRecord
{
    public required string Id { get; init; }
    public required string ProjectId { get; init; }
    public EvidenceKind Kind { get; init; }
    public required string Title { get; init; }
    public string Summary { get; init; } = string.Empty;
    public required string SourceUri { get; init; }
    public string? SourceRef { get; init; }
    public string ContentHash { get; init; } = string.Empty;
    public string MetadataJson { get; init; } = "{}";
    public DateTimeOffset ObservedAt { get; init; }
    public DateTimeOffset IndexedAt { get; init; }
}

public sealed record ProjectEventRecord
{
    public required long Sequence { get; init; }
    public required string StreamId { get; init; }
    public string? ProjectId { get; init; }
    public required string Kind { get; init; }
    public required string Actor { get; init; }
    public string PayloadJson { get; init; } = "{}";
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record AgentRunRecord
{
    public required string Id { get; init; }
    public required string ProjectId { get; init; }
    public required string Operation { get; init; }
    public required string Provider { get; init; }
    public required string Model { get; init; }
    public required string Prompt { get; init; }
    public required string Response { get; init; }
    public IReadOnlyList<string> EvidenceIds { get; init; } = [];
    public bool UsedFallback { get; init; }
    public int InputTokens { get; init; }
    public int OutputTokens { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
}

public sealed record ProposalRecord
{
    public required string Id { get; init; }
    public required string ProjectId { get; init; }
    public ProposalKind Kind { get; init; }
    public ProposalStatus Status { get; init; }
    public required string Title { get; init; }
    public string Summary { get; init; } = string.Empty;
    public required string TargetPath { get; init; }
    public string BaseHash { get; init; } = string.Empty;
    public string BeforeContent { get; init; } = string.Empty;
    public string AfterContent { get; init; } = string.Empty;
    public string Diff { get; init; } = string.Empty;
    public string? AgentRunId { get; init; }
    public string CreatedBy { get; init; } = "ephemeris";
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ReviewedAt { get; init; }
    public string? ReviewMessage { get; init; }
}

public sealed record IndexRunRecord
{
    public required string Id { get; init; }
    public required string Trigger { get; init; }
    public required string Status { get; init; }
    public int ProjectsSeen { get; init; }
    public int DocumentsSeen { get; init; }
    public int RepositoriesSeen { get; init; }
    public int EvidenceChanged { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}

public sealed record ProjectMetrics(
    int Goals,
    int Milestones,
    int OpenTasks,
    int CompletedTasks,
    int Blockers,
    int Risks,
    int Decisions,
    int Evidence,
    int Progress);

public sealed record ProjectSummary(
    ProjectRecord Project,
    ProjectMetrics Metrics,
    IReadOnlyList<WorkItemRecord> NextActions,
    IReadOnlyList<WorkItemRecord> Attention);

public sealed record ProjectGraph(
    ProjectRecord Project,
    IReadOnlyList<WorkItemRecord> Nodes,
    IReadOnlyList<RelationshipRecord> Edges,
    IReadOnlyList<EvidenceRecord> Evidence,
    IReadOnlyList<AgentRunRecord> AgentRuns);

public sealed record DashboardSnapshot(
    IReadOnlyList<ProjectSummary> Projects,
    int ActiveProjects,
    int OpenTasks,
    int Blockers,
    int PendingProposals,
    IReadOnlyList<WorkItemRecord> NextActions,
    IReadOnlyList<ProjectEventRecord> RecentEvents,
    IndexRunRecord? LastIndexRun,
    DateTimeOffset GeneratedAt);

public sealed record IntelligenceResult(
    string Operation,
    string ProjectId,
    string Markdown,
    IReadOnlyDictionary<string, string> Citations,
    AgentRunRecord Run,
    ProposalRecord? Proposal);

public sealed record PulseScoreBreakdown(
    int Leverage,
    int Urgency,
    int Readiness,
    int TimeFit,
    int EnergyFit,
    int Momentum,
    int EvidenceConfidence,
    int Penalty,
    int Total);

public sealed record PulseCitation(
    string Key,
    string Label,
    string SourceUri,
    EvidenceKind? Kind = null);

public sealed record PulseRecommendation
{
    public required string Id { get; init; }
    public int Rank { get; init; }
    public required string ProjectId { get; init; }
    public required string ProjectSlug { get; init; }
    public required string ProjectName { get; init; }
    public string? WorkItemId { get; init; }
    public WorkItemKind? WorkItemKind { get; init; }
    public required string Title { get; init; }
    public required string Objective { get; init; }
    public int Score { get; init; }
    public int EstimateMinutes { get; init; }
    public int Confidence { get; init; }
    public required string WhyNow { get; init; }
    public required string FirstStep { get; init; }
    public required string DefinitionOfDone { get; init; }
    public required PulseScoreBreakdown Breakdown { get; init; }
    public IReadOnlyList<string> Reasons { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<PulseCitation> Citations { get; init; } = [];
}

public sealed record PulsePlanRecord
{
    public required string Id { get; init; }
    public required string Actor { get; init; }
    public int AvailableMinutes { get; init; }
    public PulseEnergy Energy { get; init; }
    public PulseMode Mode { get; init; }
    public string Direction { get; init; } = string.Empty;
    public string? ProjectFilter { get; init; }
    public int CandidateCount { get; init; }
    public int ExcludedCount { get; init; }
    public IReadOnlyList<PulseRecommendation> Recommendations { get; init; } = [];
    public DateTimeOffset GeneratedAt { get; init; }
}

public sealed record PulseSessionRecord
{
    public required string Id { get; init; }
    public string? PlanId { get; init; }
    public string? RecommendationId { get; init; }
    public required string ProjectId { get; init; }
    public string? WorkItemId { get; init; }
    public required string Title { get; init; }
    public required string Objective { get; init; }
    public PulseSessionStatus Status { get; init; }
    public PulseEnergy Energy { get; init; }
    public PulseMode Mode { get; init; }
    public int AvailableMinutes { get; init; }
    public int PlannedMinutes { get; init; }
    public int RecommendationScore { get; init; }
    public string ContextMarkdown { get; init; } = string.Empty;
    public string? ContextAgentRunId { get; init; }
    public string? ReconcileAgentRunId { get; init; }
    public string? ReconcileProposalId { get; init; }
    public string? LogProposalId { get; init; }
    public PulseOutcome? Outcome { get; init; }
    public string ClosingSummary { get; init; } = string.Empty;
    public required string CreatedBy { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset TargetEndAt { get; init; }
    public DateTimeOffset? PausedAt { get; init; }
    public int PausedSeconds { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record PulseEntryRecord
{
    public required string Id { get; init; }
    public required string SessionId { get; init; }
    public required string ProjectId { get; init; }
    public PulseEntryKind Kind { get; init; }
    public required string Content { get; init; }
    public string? EvidenceUri { get; init; }
    public required string CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record PulseSessionDetail(
    PulseSessionRecord Session,
    ProjectRecord Project,
    WorkItemRecord? WorkItem,
    IReadOnlyList<PulseEntryRecord> Entries);

public sealed record PulseDashboardSnapshot(
    PulseSessionDetail? ActiveSession,
    IReadOnlyList<PulseSessionRecord> RecentSessions,
    PulsePlanRecord? LastPlan,
    int SessionsToday,
    int CompletedToday,
    int FocusMinutesToday,
    int StreakDays,
    DateTimeOffset GeneratedAt);

public sealed record PulseCompletionResult(
    PulseSessionDetail Session,
    IntelligenceResult? Reconciliation,
    ProposalRecord? LogProposal);

public sealed class CreateProjectRequest
{
    [Required, StringLength(160, MinimumLength = 1)]
    public required string Name { get; init; }

    [StringLength(4_000)]
    public string Summary { get; init; } = string.Empty;

    public ProjectStatus Status { get; init; } = ProjectStatus.Active;
    public string? PrimarySourcePath { get; init; }
    public string? RepositoryPath { get; init; }
    public string? RepositoryUrl { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
}

public sealed class UpdateProjectRequest
{
    [StringLength(160, MinimumLength = 1)]
    public string? Name { get; init; }

    [StringLength(4_000)]
    public string? Summary { get; init; }

    public ProjectStatus? Status { get; init; }
    public ProjectHealth? Health { get; init; }
    public string? PrimarySourcePath { get; init; }
    public string? RepositoryPath { get; init; }
    public string? RepositoryUrl { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
}

public sealed class CreateWorkItemRequest
{
    public string? ParentId { get; init; }
    public WorkItemKind Kind { get; init; } = WorkItemKind.Task;

    [Required, StringLength(500, MinimumLength = 1)]
    public required string Title { get; init; }

    [StringLength(10_000)]
    public string Description { get; init; } = string.Empty;

    public WorkItemStatus Status { get; init; } = WorkItemStatus.Ready;
    [Range(0, 4)] public int Priority { get; init; } = 2;
    [Range(0, 100)] public int Progress { get; init; }
    public DateTimeOffset? DueAt { get; init; }
}

public sealed class UpdateWorkItemRequest
{
    [StringLength(500, MinimumLength = 1)]
    public string? Title { get; init; }

    [StringLength(10_000)]
    public string? Description { get; init; }

    public WorkItemStatus? Status { get; init; }
    [Range(0, 4)] public int? Priority { get; init; }
    [Range(0, 100)] public int? Progress { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public bool ClearDueAt { get; init; }
}

public sealed class CreateRelationshipRequest
{
    [Required] public required string FromId { get; init; }
    [Required] public required string ToId { get; init; }
    public RelationshipKind Kind { get; init; } = RelationshipKind.DependsOn;
    [StringLength(1_000)] public string Summary { get; init; } = string.Empty;
}

public sealed class IntelligenceOperationRequest
{
    [StringLength(4_000)] public string Instruction { get; init; } = string.Empty;
    public bool CreateProposal { get; init; } = true;
    public bool AppendFeatureCandidates { get; init; }
}

public sealed class UpdateLlmProviderRequest
{
    [Required, StringLength(32)] public required string Provider { get; init; }
    [StringLength(200)] public string Model { get; init; } = string.Empty;
    [StringLength(2_048)] public string Endpoint { get; init; } = string.Empty;
}

public sealed class DecisionRequest
{
    [Required, StringLength(500)] public required string Title { get; init; }
    [Required, StringLength(10_000)] public required string Rationale { get; init; }
}

public sealed class PulsePlanRequest
{
    [Range(15, 720)] public int AvailableMinutes { get; init; } = 90;
    public PulseEnergy Energy { get; init; } = PulseEnergy.Medium;
    public PulseMode Mode { get; init; } = PulseMode.Balanced;
    [StringLength(2_000)] public string Direction { get; init; } = string.Empty;
    [StringLength(200)] public string? Project { get; init; }
}

public sealed class PulseStartRequest
{
    [Required, StringLength(64)] public required string PlanId { get; init; }
    [Required, StringLength(128)] public required string RecommendationId { get; init; }
    [StringLength(4_000)] public string? Objective { get; init; }
}

public sealed class PulseEntryRequest
{
    public PulseEntryKind Kind { get; init; } = PulseEntryKind.Note;
    [Required, StringLength(10_000, MinimumLength = 1)] public required string Content { get; init; }
    [StringLength(2_048)] public string? EvidenceUri { get; init; }
    public bool AffectTaskStatus { get; init; }
}

public sealed class PulseCompleteRequest
{
    public PulseOutcome Outcome { get; init; } = PulseOutcome.Partial;
    [Required, StringLength(10_000, MinimumLength = 1)] public required string Summary { get; init; }
    public bool ConfirmTaskComplete { get; init; }
    public bool GenerateReconciliation { get; init; } = true;
    public bool GenerateLogProposal { get; init; } = true;
}

public sealed class PulseAbandonRequest
{
    [Required, StringLength(4_000, MinimumLength = 1)] public required string Reason { get; init; }
}
