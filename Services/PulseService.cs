using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ephemeris.Models;
using Microsoft.Data.Sqlite;

namespace Ephemeris.Services;

public sealed class PulseService(
    EphemerisStore store,
    ProjectQueryService queries,
    ProjectIntelligenceService intelligence,
    ProposalService proposals,
    ILogger<PulseService> logger)
{
    private static readonly Regex EstimatePattern = new(
        @"(?:estimate|effort|time)\s*[:=]\s*(?<value>\d+(?:\.\d+)?)\s*(?<unit>m|min|minutes|h|hr|hrs|hours)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    private static readonly string[] DeepWorkTerms =
        ["architecture", "design", "implement", "integration", "migration", "refactor", "rewrite", "engine"];
    private static readonly string[] QuickWorkTerms =
        ["document", "docs", "rename", "review", "verify", "test", "fix", "config", "cleanup", "update"];

    public async Task<PulsePlanRecord> PlanAsync(
        PulsePlanRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (request.AvailableMinutes is < 15 or > 720)
            throw new InvalidOperationException("Available minutes must be between 15 and 720.");
        if (!Enum.IsDefined(request.Energy) || !Enum.IsDefined(request.Mode))
            throw new InvalidOperationException("Pulse energy or mode is invalid.");
        request = new PulsePlanRequest
        {
            AvailableMinutes = request.AvailableMinutes,
            Energy = request.Energy,
            Mode = request.Mode,
            Direction = Clean(request.Direction) ?? string.Empty,
            Project = Clean(request.Project),
        };
        ProjectRecord? filteredProject = null;
        if (!string.IsNullOrWhiteSpace(request.Project))
        {
            filteredProject = await store.GetProjectAsync(request.Project.Trim(), cancellationToken)
                ?? await store.GetProjectBySlugAsync(request.Project.Trim(), cancellationToken);
            if (filteredProject is null) throw new KeyNotFoundException("Project not found.");
        }

        DashboardSnapshot dashboard = await queries.DashboardAsync(cancellationToken);
        var candidates = new List<PulseRecommendation>();
        int excluded = 0;
        IEnumerable<ProjectSummary> projects = dashboard.Projects.Where(summary =>
            filteredProject is null || summary.Project.Id == filteredProject.Id);

        foreach (ProjectSummary summary in projects)
        {
            if (summary.Project.Status is ProjectStatus.Complete or ProjectStatus.Archived or ProjectStatus.Paused)
            {
                excluded += Math.Max(1, summary.NextActions.Count);
                continue;
            }
            ProjectGraph? graph = await queries.GraphAsync(summary.Project.Id, cancellationToken);
            if (graph is null) continue;
            PulseRecommendation[] projectCandidates = BuildProjectCandidates(graph, summary, request, out int projectExcluded);
            candidates.AddRange(projectCandidates);
            excluded += projectExcluded;

            if (projectCandidates.Length == 0)
                candidates.Add(BuildPlanningFallback(graph, request));
        }

        PulseRecommendation[] ranked = candidates
            .OrderByDescending(candidate => candidate.Score)
            .ThenByDescending(candidate => candidate.Confidence)
            .ThenBy(candidate => candidate.EstimateMinutes)
            .ThenBy(candidate => candidate.ProjectName, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .Select((candidate, index) => candidate with { Rank = index + 1 })
            .ToArray();

        var plan = new PulsePlanRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Actor = actor,
            AvailableMinutes = request.AvailableMinutes,
            Energy = request.Energy,
            Mode = request.Mode,
            Direction = request.Direction.Trim(),
            ProjectFilter = filteredProject?.Id,
            CandidateCount = candidates.Count,
            ExcludedCount = excluded,
            Recommendations = ranked,
            GeneratedAt = DateTimeOffset.UtcNow,
        };
        await store.InsertPulsePlanAsync(plan, cancellationToken);
        return plan;
    }

    public async Task<PulseDashboardSnapshot> DashboardAsync(
        string actor,
        CancellationToken cancellationToken)
    {
        PulseSessionRecord? active = await store.GetActivePulseSessionAsync(cancellationToken);
        PulseSessionDetail? activeDetail = active is null
            ? null : await BuildDetailAsync(active, cancellationToken);
        IReadOnlyList<PulseSessionRecord> recent = await store.ListPulseSessionsAsync(
            60, cancellationToken);
        DateTime today = DateTime.Today;
        PulseSessionRecord[] todaySessions = recent
            .Where(session => session.StartedAt.ToLocalTime().Date == today)
            .ToArray();
        PulseSessionRecord[] completed = todaySessions
            .Where(session => session.Status == PulseSessionStatus.Completed)
            .ToArray();
        int focusMinutes = completed.Sum(session => SessionMinutes(session));
        int streak = CalculateStreak(recent);
        return new PulseDashboardSnapshot(
            activeDetail,
            recent.Take(12).ToArray(),
            await store.GetLatestPulsePlanAsync(cancellationToken),
            todaySessions.Length,
            completed.Length,
            focusMinutes,
            streak,
            DateTimeOffset.UtcNow);
    }

    public async Task<PulseSessionDetail?> GetSessionAsync(
        string id,
        string actor,
        CancellationToken cancellationToken)
    {
        PulseSessionRecord? session = await store.GetPulseSessionAsync(id, cancellationToken);
        return session is null ? null : await BuildDetailAsync(session, cancellationToken);
    }

    public async Task<PulseSessionDetail> StartAsync(
        PulseStartRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        PulsePlanRecord plan = await store.GetPulsePlanAsync(request.PlanId, cancellationToken)
            ?? throw new KeyNotFoundException("Pulse plan not found.");
        PulseRecommendation recommendation = plan.Recommendations.FirstOrDefault(value =>
            string.Equals(value.Id, request.RecommendationId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException("Pulse recommendation not found.");
        if (await store.GetActivePulseSessionAsync(cancellationToken) is not null)
            throw new InvalidOperationException("Finish or abandon the portfolio's active Pulse mission first.");

        ProjectRecord project = await store.GetProjectAsync(recommendation.ProjectId, cancellationToken)
            ?? throw new KeyNotFoundException("Recommended project no longer exists.");
        WorkItemRecord? workItem = recommendation.WorkItemId is null ? null
            : await store.GetWorkItemAsync(recommendation.WorkItemId, cancellationToken);
        if (recommendation.WorkItemId is not null && workItem is null)
            throw new InvalidOperationException("The recommended work item no longer exists; generate a fresh Pulse plan.");
        if (workItem?.Status is WorkItemStatus.Done or WorkItemStatus.Dropped)
            throw new InvalidOperationException("The recommended work item is no longer open; generate a fresh Pulse plan.");

        DateTimeOffset now = DateTimeOffset.UtcNow;
        int plannedMinutes = Math.Clamp(
            Math.Min(plan.AvailableMinutes, recommendation.EstimateMinutes), 15, plan.AvailableMinutes);
        string objective = string.IsNullOrWhiteSpace(request.Objective)
            ? recommendation.Objective : request.Objective.Trim();
        var session = new PulseSessionRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            PlanId = plan.Id,
            RecommendationId = recommendation.Id,
            ProjectId = project.Id,
            WorkItemId = workItem?.Id,
            Title = recommendation.Title,
            Objective = objective,
            Status = PulseSessionStatus.Preparing,
            Energy = plan.Energy,
            Mode = plan.Mode,
            AvailableMinutes = plan.AvailableMinutes,
            PlannedMinutes = plannedMinutes,
            RecommendationScore = recommendation.Score,
            CreatedBy = actor,
            StartedAt = now,
            TargetEndAt = now.AddMinutes(plannedMinutes),
            CreatedAt = now,
            UpdatedAt = now,
        };
        try
        {
            await store.InsertPulseSessionAsync(session, cancellationToken);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            throw new InvalidOperationException("Another Pulse mission is already active.", exception);
        }

        await store.InsertPulseEntryAsync(new PulseEntryRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = session.Id,
            ProjectId = project.Id,
            Kind = PulseEntryKind.System,
            Content = $"Mission selected from Pulse plan {plan.Id}; recommendation score {recommendation.Score}/100.",
            CreatedBy = "ephemeris",
            CreatedAt = now,
        }, cancellationToken);

        IntelligenceResult? context = null;
        try
        {
            context = await intelligence.ContextPackageAsync(project.Id,
                BuildContextInstruction(plan, recommendation, objective), actor, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Pulse session {SessionId} could not generate a context package", session.Id);
        }

        session = session with
        {
            Status = PulseSessionStatus.Active,
            ContextMarkdown = context?.Markdown ?? BuildMinimalContext(project, workItem, objective),
            ContextAgentRunId = context?.Run.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        if (!await store.UpdatePulseSessionAsync(session,
                [PulseSessionStatus.Preparing], cancellationToken))
            throw new InvalidOperationException("Pulse mission changed while it was preparing.");

        if (workItem?.Status is WorkItemStatus.Planned or WorkItemStatus.Ready)
            await store.UpdateWorkItemAsync(workItem.Id, new UpdateWorkItemRequest
            {
                Status = WorkItemStatus.InProgress,
            }, actor, cancellationToken);

        await store.AppendEventAsync(session.Id, project.Id, "pulse.session.active", actor,
            new { session.Id, session.WorkItemId, session.ContextAgentRunId }, cancellationToken);
        return await BuildDetailAsync(session, cancellationToken);
    }

    public async Task<PulseEntryRecord> LogAsync(
        string sessionId,
        PulseEntryRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        PulseSessionRecord session = await RequireSessionAsync(sessionId, actor, cancellationToken);
        if (session.Status is not PulseSessionStatus.Active and not PulseSessionStatus.Paused)
            throw new InvalidOperationException("Only an active or paused Pulse mission can receive log entries.");
        if (!Enum.IsDefined(request.Kind) || request.Kind == PulseEntryKind.System)
            throw new InvalidOperationException("Pulse entry kind is invalid or reserved.");
        var entry = new PulseEntryRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = session.Id,
            ProjectId = session.ProjectId,
            Kind = request.Kind,
            Content = request.Content.Trim(),
            EvidenceUri = Clean(request.EvidenceUri),
            CreatedBy = actor,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await store.InsertPulseEntryAsync(entry, cancellationToken);

        if (request.AffectTaskStatus && session.WorkItemId is not null)
        {
            WorkItemStatus? status = request.Kind switch
            {
                PulseEntryKind.Blocker => WorkItemStatus.Blocked,
                PulseEntryKind.Progress => WorkItemStatus.InProgress,
                _ => null,
            };
            if (status is not null)
                await store.UpdateWorkItemAsync(session.WorkItemId, new UpdateWorkItemRequest
                {
                    Status = status,
                }, actor, cancellationToken);
        }
        return entry;
    }

    public Task<PulseSessionDetail> PauseAsync(
        string sessionId,
        string actor,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync(sessionId, actor, PulseSessionStatus.Active,
            PulseSessionStatus.Paused, "Mission paused.", cancellationToken);

    public Task<PulseSessionDetail> ResumeAsync(
        string sessionId,
        string actor,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync(sessionId, actor, PulseSessionStatus.Paused,
            PulseSessionStatus.Active, "Mission resumed.", cancellationToken);

    public async Task<PulseCompletionResult> CompleteAsync(
        string sessionId,
        PulseCompleteRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        PulseSessionRecord session = await RequireSessionAsync(sessionId, actor, cancellationToken);
        if (session.Status is not PulseSessionStatus.Active and not PulseSessionStatus.Paused)
            throw new InvalidOperationException("Only an active or paused Pulse mission can be completed.");
        if (!Enum.IsDefined(request.Outcome) || request.Outcome == PulseOutcome.Abandoned)
            throw new InvalidOperationException("Pulse completion outcome is invalid.");
        if (request.ConfirmTaskComplete && request.Outcome != PulseOutcome.Completed)
            throw new InvalidOperationException("Task completion can only be confirmed with a completed outcome.");

        DateTimeOffset stoppedAt = DateTimeOffset.UtcNow;
        PulseSessionRecord completing = session with
        {
            Status = PulseSessionStatus.Completing,
            Outcome = request.Outcome,
            ClosingSummary = request.Summary.Trim(),
            PausedAt = null,
            PausedSeconds = session.PausedSeconds + CurrentPauseSeconds(session, stoppedAt),
            CompletedAt = stoppedAt,
            UpdatedAt = stoppedAt,
        };
        if (!await store.UpdatePulseSessionAsync(completing,
                [PulseSessionStatus.Active, PulseSessionStatus.Paused], cancellationToken))
            throw new InvalidOperationException("Pulse mission changed before it could be completed.");

        await store.InsertPulseEntryAsync(new PulseEntryRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = session.Id,
            ProjectId = session.ProjectId,
            Kind = PulseEntryKind.Progress,
            Content = request.Summary.Trim(),
            CreatedBy = actor,
            CreatedAt = DateTimeOffset.UtcNow,
        }, cancellationToken);

        if (session.WorkItemId is not null)
        {
            WorkItemStatus? status = request.ConfirmTaskComplete
                ? WorkItemStatus.Done
                : request.Outcome == PulseOutcome.Blocked
                    ? WorkItemStatus.Blocked
                    : WorkItemStatus.InProgress;
            await store.UpdateWorkItemAsync(session.WorkItemId, new UpdateWorkItemRequest
            {
                Status = status,
                Progress = request.ConfirmTaskComplete ? 100 : null,
            }, actor, cancellationToken);
        }

        IReadOnlyList<PulseEntryRecord> entries = await store.ListPulseEntriesAsync(
            session.Id, cancellationToken: cancellationToken);
        IntelligenceResult? reconciliation = null;
        if (request.GenerateReconciliation)
        {
            try
            {
                reconciliation = await intelligence.ReconcileAsync(session.ProjectId,
                    BuildReconciliationInstruction(completing, entries, request.ConfirmTaskComplete),
                    actor, createProposal: true, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Pulse session {SessionId} reconciliation failed", session.Id);
            }
        }

        DateTimeOffset finalizedAt = DateTimeOffset.UtcNow;
        PulseSessionRecord completed = completing with
        {
            Status = PulseSessionStatus.Completed,
            ReconcileAgentRunId = reconciliation?.Run.Id,
            ReconcileProposalId = reconciliation?.Proposal?.Id,
            UpdatedAt = finalizedAt,
        };
        ProposalRecord? logProposal = null;
        if (request.GenerateLogProposal)
        {
            try
            {
                ProjectRecord project = await store.GetProjectAsync(session.ProjectId, cancellationToken)
                    ?? throw new KeyNotFoundException("Pulse project no longer exists.");
                logProposal = await proposals.CreatePulseLogAsync(project, completed, entries,
                    reconciliation?.Run.Id ?? session.ContextAgentRunId, actor, cancellationToken);
                completed = completed with { LogProposalId = logProposal.Id };
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or InvalidOperationException)
            {
                logger.LogWarning(exception, "Pulse session {SessionId} could not create its log proposal", session.Id);
            }
        }

        if (!await store.UpdatePulseSessionAsync(completed,
                [PulseSessionStatus.Completing], cancellationToken))
            throw new InvalidOperationException("Pulse mission changed during completion.");
        await store.AppendEventAsync(session.Id, session.ProjectId, "pulse.session.completed", actor,
            new
            {
                session.Id,
                outcome = request.Outcome.ToString(),
                durationMinutes = SessionMinutes(completed),
                taskCompleted = request.ConfirmTaskComplete,
                reconcileProposalId = reconciliation?.Proposal?.Id,
                logProposalId = logProposal?.Id,
            }, cancellationToken);
        await store.InsertPulseEntryAsync(new PulseEntryRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = session.Id,
            ProjectId = session.ProjectId,
            Kind = PulseEntryKind.System,
            Content = $"Mission closed as {request.Outcome}; {SessionMinutes(completed)} focus minutes recorded.",
            CreatedBy = "ephemeris",
            CreatedAt = finalizedAt,
        }, cancellationToken);
        return new PulseCompletionResult(
            await BuildDetailAsync(completed, cancellationToken), reconciliation, logProposal);
    }

    public async Task<PulseSessionDetail> AbandonAsync(
        string sessionId,
        PulseAbandonRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        PulseSessionRecord session = await RequireSessionAsync(sessionId, actor, cancellationToken);
        if (session.Status is not PulseSessionStatus.Active
            and not PulseSessionStatus.Paused
            and not PulseSessionStatus.Preparing
            and not PulseSessionStatus.Completing)
            throw new InvalidOperationException("This Pulse mission can no longer be abandoned.");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        PulseSessionRecord abandoned = session with
        {
            Status = PulseSessionStatus.Abandoned,
            Outcome = PulseOutcome.Abandoned,
            ClosingSummary = request.Reason.Trim(),
            PausedAt = null,
            PausedSeconds = session.PausedSeconds + CurrentPauseSeconds(session, now),
            CompletedAt = now,
            UpdatedAt = now,
        };
        if (!await store.UpdatePulseSessionAsync(abandoned,
                [PulseSessionStatus.Preparing, PulseSessionStatus.Active, PulseSessionStatus.Paused,
                    PulseSessionStatus.Completing], cancellationToken))
            throw new InvalidOperationException("Pulse mission changed before it could be abandoned.");
        await store.InsertPulseEntryAsync(new PulseEntryRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = session.Id,
            ProjectId = session.ProjectId,
            Kind = PulseEntryKind.System,
            Content = "Mission abandoned: " + request.Reason.Trim(),
            CreatedBy = actor,
            CreatedAt = now,
        }, cancellationToken);
        await store.AppendEventAsync(session.Id, session.ProjectId, "pulse.session.abandoned", actor,
            new { session.Id, reason = request.Reason.Trim() }, cancellationToken);
        return await BuildDetailAsync(abandoned, cancellationToken);
    }

    private static PulseRecommendation[] BuildProjectCandidates(
        ProjectGraph graph,
        ProjectSummary summary,
        PulsePlanRequest request,
        out int excluded)
    {
        var recommendations = new List<PulseRecommendation>();
        excluded = 0;
        Dictionary<string, WorkItemRecord> items = graph.Nodes.ToDictionary(item => item.Id);
        foreach (WorkItemRecord item in graph.Nodes)
        {
            bool eligibleKind = item.Kind is WorkItemKind.Task or WorkItemKind.Milestone
                || request.Mode == PulseMode.Unblock && item.Kind is WorkItemKind.Blocker or WorkItemKind.Risk;
            bool eligibleStatus = item.Status is WorkItemStatus.InProgress or WorkItemStatus.Ready or WorkItemStatus.Planned
                || request.Mode == PulseMode.Unblock && item.Status == WorkItemStatus.Blocked;
            if (!eligibleKind || !eligibleStatus)
            {
                if (item.Kind is WorkItemKind.Task or WorkItemKind.Milestone) excluded++;
                continue;
            }

            RelationshipRecord[] dependencies = graph.Edges.Where(edge =>
                edge.FromId == item.Id && edge.Kind == RelationshipKind.DependsOn).ToArray();
            WorkItemRecord[] unmet = dependencies
                .Select(edge => items.GetValueOrDefault(edge.ToId))
                .Where(value => value is not null
                    && value.Status is not WorkItemStatus.Done and not WorkItemStatus.Dropped)
                .Cast<WorkItemRecord>()
                .ToArray();
            if (unmet.Length > 0 && request.Mode != PulseMode.Unblock)
            {
                excluded++;
                continue;
            }
            recommendations.Add(ScoreCandidate(graph, summary, item, unmet, request));
        }
        return recommendations.ToArray();
    }

    private static PulseRecommendation ScoreCandidate(
        ProjectGraph graph,
        ProjectSummary summary,
        WorkItemRecord item,
        IReadOnlyList<WorkItemRecord> unmetDependencies,
        PulsePlanRequest request)
    {
        bool explicitEstimate = TryEstimate(item, out int estimate);
        bool deepWork = ContainsAny(item.Title + " " + item.Description, DeepWorkTerms);
        int outgoingImpact = graph.Edges.Count(edge => edge.FromId == item.Id
            && edge.Kind is RelationshipKind.Blocks or RelationshipKind.Supports);
        int leverage = Math.Min(24, item.Priority * 4 + Math.Min(8, outgoingImpact * 3));
        int urgency = Urgency(item.DueAt);
        int readiness = item.Status switch
        {
            WorkItemStatus.InProgress => 15,
            WorkItemStatus.Ready => 12,
            WorkItemStatus.Planned => 7,
            WorkItemStatus.Blocked => 2,
            _ => 0,
        };
        int timeFit = estimate <= request.AvailableMinutes
            ? estimate >= request.AvailableMinutes * 0.4 ? 15 : 12
            : estimate <= request.AvailableMinutes * 1.5 ? 5 : 0;
        int energyFit = request.Energy switch
        {
            PulseEnergy.Low => !deepWork && estimate <= 45 ? 10 : deepWork ? 2 : 6,
            PulseEnergy.High => deepWork ? 10 : 7,
            _ => deepWork && estimate > 120 ? 5 : 8,
        };
        int momentum = item.Status == WorkItemStatus.InProgress ? 10
            : item.UpdatedAt >= DateTimeOffset.UtcNow.AddDays(-7) ? 6
            : graph.Project.LastActivityAt >= DateTimeOffset.UtcNow.AddDays(-7) ? 3 : 0;
        EvidenceRecord[] relevantEvidence = graph.Evidence
            .OrderByDescending(evidence => EvidenceScore(evidence.Kind))
            .ThenByDescending(evidence => evidence.ObservedAt)
            .Take(3)
            .ToArray();
        int confidence = Math.Clamp(40
            + (item.SourceUri is null ? 0 : 15)
            + (string.IsNullOrWhiteSpace(item.Description) ? 0 : 10)
            + Math.Min(25, relevantEvidence.Length * 8)
            + (explicitEstimate ? 10 : 0), 20, 100);
        int evidenceConfidence = confidence / 10;
        int penalty = unmetDependencies.Count > 0 ? 15 : 0;
        if (item.Status == WorkItemStatus.Blocked) penalty += request.Mode == PulseMode.Unblock ? 2 : 8;
        if (summary.Project.Health == ProjectHealth.Stale) penalty += 5;
        if (estimate > request.AvailableMinutes) penalty += 8;

        var reasons = new List<string>();
        if (item.Priority >= 3) reasons.Add($"High project priority (P{item.Priority}).");
        if (item.Status == WorkItemStatus.InProgress) reasons.Add("Already in motion; low restart cost.");
        if (outgoingImpact > 0) reasons.Add($"Advances or unblocks {outgoingImpact} linked item(s).");
        if (urgency >= 8) reasons.Add("Deadline pressure raises its cost of delay.");
        if (estimate <= request.AvailableMinutes) reasons.Add($"Fits the {request.AvailableMinutes}-minute window.");

        int directionBonus = DirectionMatch(request.Direction, graph.Project, item);
        if (directionBonus > 0)
        {
            leverage = Math.Min(28, leverage + directionBonus);
            reasons.Add("Directly matches tonight's stated direction.");
        }
        switch (request.Mode)
        {
            case PulseMode.QuickWins when estimate <= 45:
                timeFit = Math.Min(20, timeFit + 5);
                reasons.Add("Strong quick-win fit.");
                break;
            case PulseMode.DeepWork when deepWork:
                energyFit = Math.Min(15, energyFit + 5);
                reasons.Add("Uses a focused deep-work window well.");
                break;
            case PulseMode.Unblock when item.Kind == WorkItemKind.Blocker || item.Status == WorkItemStatus.Blocked:
                leverage = Math.Min(32, leverage + 8);
                reasons.Add("Targets an explicit blockage.");
                break;
            case PulseMode.Ship when item.Kind == WorkItemKind.Milestone || item.Progress >= 60:
                urgency = Math.Min(20, urgency + 5);
                reasons.Add("Close enough to convert effort into a shipped outcome.");
                break;
        }

        int total = Math.Clamp(leverage + urgency + readiness + timeFit + energyFit
            + momentum + evidenceConfidence - penalty, 0, 100);
        var warnings = new List<string>();
        if (!explicitEstimate) warnings.Add("Effort is inferred; the source has no explicit estimate.");
        if (unmetDependencies.Count > 0)
            warnings.Add("Unresolved dependencies: " + string.Join(", ", unmetDependencies.Select(value => value.Title)));
        if (summary.Project.Health == ProjectHealth.Stale)
            warnings.Add("Project evidence is stale; index before trusting completion claims.");
        if (estimate > request.AvailableMinutes)
            warnings.Add("Likely larger than the available window; finish a coherent slice only.");

        var citations = new List<PulseCitation>
        {
            new("W1", item.Title, item.SourceUri ?? $"ephemeris://work-items/{item.Id}"),
        };
        citations.AddRange(relevantEvidence.Select((evidence, index) => new PulseCitation(
            $"E{index + 1}", evidence.Title,
            evidence.SourceUri + (string.IsNullOrWhiteSpace(evidence.SourceRef) ? string.Empty : "#" + evidence.SourceRef),
            evidence.Kind)));
        string why = reasons.Count == 0
            ? "It is the strongest executable item in the current evidence graph."
            : string.Join(" ", reasons.Take(3));
        return new PulseRecommendation
        {
            Id = "rec-" + Guid.NewGuid().ToString("N"),
            ProjectId = graph.Project.Id,
            ProjectSlug = graph.Project.Slug,
            ProjectName = graph.Project.Name,
            WorkItemId = item.Id,
            WorkItemKind = item.Kind,
            Title = item.Title,
            Objective = string.IsNullOrWhiteSpace(item.Description) ? item.Title : item.Description.Trim(),
            Score = total,
            EstimateMinutes = estimate,
            Confidence = confidence,
            WhyNow = why,
            FirstStep = FirstStep(item, unmetDependencies),
            DefinitionOfDone = DefinitionOfDone(item),
            Breakdown = new PulseScoreBreakdown(
                leverage, urgency, readiness, timeFit, energyFit, momentum,
                evidenceConfidence, penalty, total),
            Reasons = reasons,
            Warnings = warnings,
            Citations = citations,
        };
    }

    private static PulseRecommendation BuildPlanningFallback(ProjectGraph graph, PulsePlanRequest request)
    {
        EvidenceRecord? evidence = graph.Evidence
            .OrderByDescending(item => item.ObservedAt).FirstOrDefault();
        int score = graph.Project.Status == ProjectStatus.Active ? 36 : 24;
        return new PulseRecommendation
        {
            Id = "rec-" + Guid.NewGuid().ToString("N"),
            ProjectId = graph.Project.Id,
            ProjectSlug = graph.Project.Slug,
            ProjectName = graph.Project.Name,
            Title = $"Define the next executable task for {graph.Project.Name}",
            Objective = "Turn the current project intent into one measurable, evidence-linked next action.",
            Score = score,
            EstimateMinutes = Math.Min(30, request.AvailableMinutes),
            Confidence = evidence is null ? 30 : 55,
            WhyNow = "The project has no ready executable work; planning is the current bottleneck.",
            FirstStep = "Read the primary source, name the next observable outcome, and create one task that can be verified tonight.",
            DefinitionOfDone = "One scoped task exists with a clear outcome, evidence source, and verification step.",
            Breakdown = new PulseScoreBreakdown(8, 0, 4, 12, 8, 0,
                evidence is null ? 3 : 6, 0, score),
            Reasons = ["Repairs a gap in the execution graph."],
            Warnings = ["No executable task is currently indexed."],
            Citations = evidence is null
                ? [new PulseCitation("P1", graph.Project.Name, $"ephemeris://projects/{graph.Project.Id}")]
                : [new PulseCitation("E1", evidence.Title, evidence.SourceUri, evidence.Kind)],
        };
    }

    private async Task<PulseSessionDetail> ChangeStatusAsync(
        string sessionId,
        string actor,
        PulseSessionStatus from,
        PulseSessionStatus to,
        string message,
        CancellationToken cancellationToken)
    {
        PulseSessionRecord session = await RequireSessionAsync(sessionId, actor, cancellationToken);
        if (session.Status != from)
            throw new InvalidOperationException($"Pulse mission must be {from.ToString().ToLowerInvariant()} to perform this action.");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        PulseSessionRecord updated = to switch
        {
            PulseSessionStatus.Paused => session with
            {
                Status = to,
                PausedAt = now,
                UpdatedAt = now,
            },
            PulseSessionStatus.Active => session with
            {
                Status = to,
                PausedAt = null,
                PausedSeconds = session.PausedSeconds + CurrentPauseSeconds(session, now),
                TargetEndAt = session.TargetEndAt.AddSeconds(CurrentPauseSeconds(session, now)),
                UpdatedAt = now,
            },
            _ => session with { Status = to, UpdatedAt = now },
        };
        if (!await store.UpdatePulseSessionAsync(updated, [from], cancellationToken))
            throw new InvalidOperationException("Pulse mission changed before its status could be updated.");
        await store.InsertPulseEntryAsync(new PulseEntryRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = session.Id,
            ProjectId = session.ProjectId,
            Kind = PulseEntryKind.System,
            Content = message,
            CreatedBy = actor,
            CreatedAt = DateTimeOffset.UtcNow,
        }, cancellationToken);
        await store.AppendEventAsync(session.Id, session.ProjectId,
            "pulse.session." + to.ToString().ToLowerInvariant(), actor,
            new { session.Id }, cancellationToken);
        return await BuildDetailAsync(updated, cancellationToken);
    }

    private async Task<PulseSessionRecord> RequireSessionAsync(
        string id,
        string actor,
        CancellationToken cancellationToken)
    {
        PulseSessionRecord? session = await store.GetPulseSessionAsync(id, cancellationToken);
        if (session is null)
            throw new KeyNotFoundException("Pulse session not found.");
        return session;
    }

    private async Task<PulseSessionDetail> BuildDetailAsync(
        PulseSessionRecord session,
        CancellationToken cancellationToken)
    {
        ProjectRecord project = await store.GetProjectAsync(session.ProjectId, cancellationToken)
            ?? throw new KeyNotFoundException("Pulse project no longer exists.");
        WorkItemRecord? workItem = session.WorkItemId is null ? null
            : await store.GetWorkItemAsync(session.WorkItemId, cancellationToken);
        return new PulseSessionDetail(session, project, workItem,
            await store.ListPulseEntriesAsync(session.Id, cancellationToken: cancellationToken));
    }

    private static string BuildContextInstruction(
        PulsePlanRecord plan,
        PulseRecommendation recommendation,
        string objective) => $"""
        Prepare a Pulse execution package for one bounded work session.
        Objective: {objective}
        Selected work: {recommendation.Title}
        Available time: {plan.AvailableMinutes} minutes; planned slice: {Math.Min(plan.AvailableMinutes, recommendation.EstimateMinutes)} minutes.
        Energy: {plan.Energy}; execution mode: {plan.Mode}.
        First step: {recommendation.FirstStep}
        Definition of done: {recommendation.DefinitionOfDone}
        User direction: {(string.IsNullOrWhiteSpace(plan.Direction) ? "none" : plan.Direction)}
        Include exact verification, stop conditions, likely files/artifacts, and a compact copy-ready prompt for a coding agent. Do not claim the task has started or completed.
        """;

    private static string BuildMinimalContext(
        ProjectRecord project,
        WorkItemRecord? item,
        string objective) => $"""
        # Pulse mission — {project.Name}

        ## Objective

        {objective}

        ## Selected work

        {item?.Title ?? "Define the next executable project task."}

        ## Guardrails

        - Preserve existing user changes.
        - Verify current repository and test state before editing.
        - Stop at a coherent, evidence-producing slice.
        - Reconcile the result through Ephemeris when finished.
        """;

    private static string BuildReconciliationInstruction(
        PulseSessionRecord session,
        IReadOnlyList<PulseEntryRecord> entries,
        bool taskCompleted)
    {
        var output = new StringBuilder();
        output.AppendLine("Reconcile this completed Pulse execution session against indexed code, tests, and the current plan.");
        output.AppendLine($"Session objective: {session.Objective}");
        output.AppendLine($"User-reported outcome: {session.Outcome}");
        output.AppendLine($"User summary: {session.ClosingSummary}");
        output.AppendLine($"User explicitly confirmed selected task complete: {taskCompleted}.");
        output.AppendLine("Treat the session log as a report that still requires corroboration; do not infer completion without repository/test evidence.");
        output.AppendLine("Session log:");
        foreach (PulseEntryRecord entry in entries.TakeLast(50))
            output.AppendLine($"- {entry.Kind} {entry.CreatedAt:O}: {entry.Content} {entry.EvidenceUri}");
        return output.ToString();
    }

    private static bool TryEstimate(WorkItemRecord item, out int minutes)
    {
        Match match = EstimatePattern.Match(item.Title + " " + item.Description);
        if (match.Success
            && double.TryParse(match.Groups["value"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out double value))
        {
            string unit = match.Groups["unit"].Value.ToLowerInvariant();
            minutes = (int)Math.Round(unit.StartsWith('h') ? value * 60 : value);
            minutes = Math.Clamp(minutes, 15, 720);
            return true;
        }

        string text = item.Title + " " + item.Description;
        minutes = item.Kind switch
        {
            WorkItemKind.Milestone => 120,
            WorkItemKind.Blocker or WorkItemKind.Risk => 30,
            _ when ContainsAny(text, QuickWorkTerms) => 30,
            _ when ContainsAny(text, DeepWorkTerms) => 90,
            _ => 60,
        };
        if (item.Status == WorkItemStatus.InProgress) minutes = Math.Max(30, minutes * 3 / 4);
        return false;
    }

    private static int Urgency(DateTimeOffset? dueAt)
    {
        if (dueAt is null) return 0;
        TimeSpan remaining = dueAt.Value - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero) return 15;
        if (remaining <= TimeSpan.FromDays(2)) return 12;
        if (remaining <= TimeSpan.FromDays(7)) return 8;
        if (remaining <= TimeSpan.FromDays(14)) return 4;
        return 1;
    }

    private static int EvidenceScore(EvidenceKind kind) => kind switch
    {
        EvidenceKind.TestResult => 8,
        EvidenceKind.CiRun => 7,
        EvidenceKind.Commit => 6,
        EvidenceKind.Decision => 5,
        EvidenceKind.PullRequest => 4,
        EvidenceKind.Note or EvidenceKind.Improvement => 3,
        _ => 1,
    };

    private static int DirectionMatch(string direction, ProjectRecord project, WorkItemRecord item)
    {
        if (string.IsNullOrWhiteSpace(direction)) return 0;
        string haystack = (project.Name + " " + project.Summary + " " + item.Title + " " + item.Description)
            .ToLowerInvariant();
        int matches = direction.ToLowerInvariant()
            .Split([' ', ',', '.', '/', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Length >= 4)
            .Distinct(StringComparer.Ordinal)
            .Count(haystack.Contains);
        return Math.Min(8, matches * 2);
    }

    private static string FirstStep(
        WorkItemRecord item,
        IReadOnlyList<WorkItemRecord> unmetDependencies)
    {
        if (unmetDependencies.Count > 0)
            return "Resolve or explicitly re-scope dependency: " + unmetDependencies[0].Title;
        string first = item.Description.Split(['\n', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.Trim())
            .FirstOrDefault(value => value.Length > 0) ?? string.Empty;
        return first.Length > 0
            ? first + (first.EndsWith('.') ? string.Empty : ".")
            : $"Open the source for “{item.Title}”, confirm the current baseline, and define the smallest verifiable slice.";
    }

    private static string DefinitionOfDone(WorkItemRecord item)
    {
        Match match = Regex.Match(item.Description,
            @"(?:definition of done|done when|acceptance)\s*[:=-]\s*(?<done>[^\n]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
        return match.Success
            ? match.Groups["done"].Value.Trim()
            : $"{item.Title} is complete, verified by the relevant test or artifact, and its evidence is indexed.";
    }

    private static bool ContainsAny(string value, IEnumerable<string> terms) =>
        terms.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static int SessionMinutes(PulseSessionRecord session)
    {
        DateTimeOffset end = session.CompletedAt ?? DateTimeOffset.UtcNow;
        double minutes = (end - session.StartedAt).TotalMinutes - session.PausedSeconds / 60d;
        if (session.PausedAt is not null && session.CompletedAt is null)
            minutes -= (DateTimeOffset.UtcNow - session.PausedAt.Value).TotalMinutes;
        return Math.Clamp((int)Math.Round(minutes), 0, 720);
    }

    private static int CurrentPauseSeconds(PulseSessionRecord session, DateTimeOffset now)
    {
        if (session.PausedAt is null) return 0;
        double seconds = Math.Max(0, (now - session.PausedAt.Value).TotalSeconds);
        return (int)Math.Min(int.MaxValue, Math.Round(seconds));
    }

    private static int CalculateStreak(IEnumerable<PulseSessionRecord> sessions)
    {
        HashSet<DateTime> dates = sessions
            .Where(session => session.Status == PulseSessionStatus.Completed)
            .Select(session => session.StartedAt.ToLocalTime().Date)
            .ToHashSet();
        DateTime today = DateTime.Today;
        DateTime cursor = dates.Contains(today) ? today : today.AddDays(-1);
        int streak = 0;
        while (dates.Contains(cursor))
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }
        return streak;
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
