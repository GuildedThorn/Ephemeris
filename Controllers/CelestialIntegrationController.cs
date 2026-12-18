using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ephemeris.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/integrations/celestial")]
public sealed class CelestialIntegrationController(
    LocalApiTokenService token,
    ProjectQueryService queries,
    EphemerisStore store) : ControllerBase
{
    [HttpGet("snapshot")]
    public async Task<IActionResult> Snapshot(CancellationToken cancellationToken)
    {
        if (!token.Authorize(Request)) return Unauthorized();
        DashboardSnapshot dashboard = await queries.DashboardAsync(cancellationToken);
        ILookup<string, PulseSessionRecord> pulseByProject =
            (await store.ListActivePulseSessionsAsync(cancellationToken))
            .ToLookup(session => session.ProjectId);
        var systems = new List<object>();
        foreach (ProjectSummary summary in dashboard.Projects)
        {
            ProjectGraph? graph = await queries.GraphAsync(summary.Project.Id, cancellationToken);
            if (graph is null) continue;
            systems.Add(new
            {
                project = summary.Project,
                metrics = summary.Metrics,
                bodies = graph.Nodes.Select(node => new
                {
                    id = node.Id,
                    parentId = node.ParentId,
                    kind = node.Kind,
                    node.Title,
                    node.Status,
                    node.Priority,
                    node.Progress,
                    node.DueAt,
                }),
                paths = graph.Edges,
                activeAgents = graph.AgentRuns
                    .Where(run => run.FinishedAt > DateTimeOffset.UtcNow.AddHours(-24))
                    .Take(8),
                activePulse = pulseByProject[summary.Project.Id].Select(session => new
                {
                    session.Id,
                    session.WorkItemId,
                    session.Title,
                    session.Status,
                    session.Energy,
                    session.Mode,
                    session.StartedAt,
                    session.TargetEndAt,
                }),
            });
        }
        return Ok(new
        {
            schema = 2,
            revision = dashboard.RecentEvents.FirstOrDefault()?.Sequence ?? 0,
            generatedAt = dashboard.GeneratedAt,
            systems,
        });
    }

    [HttpGet("projects/{id}")]
    public async Task<IActionResult> Project(string id, CancellationToken cancellationToken)
    {
        if (!token.Authorize(Request)) return Unauthorized();
        ProjectGraph? graph = await queries.GraphAsync(id, cancellationToken);
        return graph is null ? NotFound() : Ok(graph);
    }
}
