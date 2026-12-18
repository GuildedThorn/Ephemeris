using Ephemeris.Models;

namespace Ephemeris.Services;

public sealed class ProjectQueryService(EphemerisStore store)
{
    public async Task<DashboardSnapshot> DashboardAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ProjectRecord> projects = await store.ListProjectsAsync(cancellationToken: cancellationToken);
        var summaries = new List<ProjectSummary>(projects.Count);
        foreach (ProjectRecord project in projects)
            summaries.Add(await BuildSummaryAsync(project, cancellationToken));

        WorkItemRecord[] next = summaries.SelectMany(summary => summary.NextActions)
            .OrderByDescending(item => item.Priority)
            .ThenBy(item => item.DueAt is null)
            .ThenBy(item => item.DueAt)
            .ThenByDescending(item => item.UpdatedAt)
            .Take(12)
            .ToArray();
        return new DashboardSnapshot(
            summaries.OrderBy(summary => ProjectOrder(summary.Project.Status))
                .ThenByDescending(summary => summary.Project.LastActivityAt)
                .ToArray(),
            summaries.Count(summary => summary.Project.Status == ProjectStatus.Active),
            summaries.Sum(summary => summary.Metrics.OpenTasks),
            summaries.Sum(summary => summary.Metrics.Blockers),
            await store.CountPendingProposalsAsync(cancellationToken),
            next,
            await store.ListRecentEventsAsync(limit: 30, cancellationToken: cancellationToken),
            await store.GetLatestIndexRunAsync(cancellationToken),
            DateTimeOffset.UtcNow);
    }

    public async Task<ProjectSummary?> SummaryAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        ProjectRecord? project = await store.GetProjectAsync(projectId, cancellationToken)
            ?? await store.GetProjectBySlugAsync(projectId, cancellationToken);
        return project is null ? null : await BuildSummaryAsync(project, cancellationToken);
    }

    public async Task<ProjectGraph?> GraphAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        ProjectRecord? project = await store.GetProjectAsync(projectId, cancellationToken)
            ?? await store.GetProjectBySlugAsync(projectId, cancellationToken);
        if (project is null) return null;
        return new ProjectGraph(
            project,
            await store.ListWorkItemsAsync(project.Id, cancellationToken),
            await store.ListRelationshipsAsync(project.Id, cancellationToken),
            await store.ListEvidenceAsync(project.Id, cancellationToken: cancellationToken),
            await store.ListAgentRunsAsync(project.Id, cancellationToken: cancellationToken));
    }

    private async Task<ProjectSummary> BuildSummaryAsync(
        ProjectRecord project,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkItemRecord> items = await store.ListWorkItemsAsync(project.Id, cancellationToken);
        int openTasks = items.Count(item => item.Kind == WorkItemKind.Task
            && item.Status is not WorkItemStatus.Done and not WorkItemStatus.Dropped);
        int completedTasks = items.Count(item => item.Kind == WorkItemKind.Task
            && item.Status == WorkItemStatus.Done);
        int blockers = items.Count(item => item.Kind == WorkItemKind.Blocker
            && item.Status is not WorkItemStatus.Done and not WorkItemStatus.Dropped)
            + items.Count(item => item.Status == WorkItemStatus.Blocked && item.Kind != WorkItemKind.Blocker);
        int risks = items.Count(item => item.Kind == WorkItemKind.Risk
            && item.Status is not WorkItemStatus.Done and not WorkItemStatus.Dropped);
        int totalProgressItems = openTasks + completedTasks;
        int progress = totalProgressItems == 0 ? 0
            : (int)Math.Round(completedTasks * 100d / totalProgressItems);
        int evidence = (await store.ListEvidenceAsync(project.Id, 2_000, cancellationToken)).Count;

        ProjectHealth computedHealth = ComputeHealth(project, blockers, risks);
        ProjectRecord projected = project with { Health = computedHealth };
        WorkItemRecord[] next = items
            .Where(item => item.Kind is WorkItemKind.Task or WorkItemKind.Milestone
                && item.Status is WorkItemStatus.InProgress or WorkItemStatus.Ready or WorkItemStatus.Planned)
            .OrderBy(item => item.Status == WorkItemStatus.InProgress ? 0 : 1)
            .ThenByDescending(item => item.Priority)
            .ThenBy(item => item.DueAt is null)
            .ThenBy(item => item.DueAt)
            .Take(5)
            .ToArray();
        WorkItemRecord[] attention = items
            .Where(item => item.Kind is WorkItemKind.Blocker or WorkItemKind.Risk
                || item.Status == WorkItemStatus.Blocked
                || item.DueAt < DateTimeOffset.UtcNow && item.Status != WorkItemStatus.Done)
            .OrderByDescending(item => item.Kind == WorkItemKind.Blocker || item.Status == WorkItemStatus.Blocked)
            .ThenByDescending(item => item.Priority)
            .Take(8)
            .ToArray();
        return new ProjectSummary(
            projected,
            new ProjectMetrics(
                items.Count(item => item.Kind == WorkItemKind.Goal),
                items.Count(item => item.Kind == WorkItemKind.Milestone),
                openTasks,
                completedTasks,
                blockers,
                risks,
                items.Count(item => item.Kind == WorkItemKind.Decision),
                evidence,
                progress),
            next,
            attention);
    }

    private static ProjectHealth ComputeHealth(ProjectRecord project, int blockers, int risks)
    {
        if (project.Status == ProjectStatus.Blocked || blockers > 0) return ProjectHealth.Blocked;
        if (project.Status == ProjectStatus.Active
            && project.LastActivityAt is { } activity
            && activity < DateTimeOffset.UtcNow.AddDays(-30)) return ProjectHealth.Stale;
        if (risks > 0) return ProjectHealth.AtRisk;
        if (project.Status == ProjectStatus.Active) return ProjectHealth.OnTrack;
        return project.Health;
    }

    private static int ProjectOrder(ProjectStatus status) => status switch
    {
        ProjectStatus.Active => 0,
        ProjectStatus.Blocked => 1,
        ProjectStatus.Idea => 2,
        ProjectStatus.Paused => 3,
        ProjectStatus.Complete => 4,
        _ => 5,
    };
}
