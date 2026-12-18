using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedOnly")]
[Route("api/projects")]
public sealed class ProjectsController(
    EphemerisStore store,
    ProjectQueryService queries,
    IHubContext<RealtimeHub> hub) : ControllerBase
{
    private string Actor => User.FindFirst("name")?.Value ?? "unknown";

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        DashboardSnapshot dashboard = await queries.DashboardAsync(cancellationToken);
        return Ok(dashboard.Projects);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
    {
        ProjectSummary? summary = await queries.SummaryAsync(id, cancellationToken);
        return summary is null ? NotFound() : Ok(summary);
    }

    [HttpGet("{id}/graph")]
    public async Task<IActionResult> Graph(string id, CancellationToken cancellationToken)
    {
        ProjectGraph? graph = await queries.GraphAsync(id, cancellationToken);
        return graph is null ? NotFound() : Ok(graph);
    }

    [HttpGet("{id}/evidence")]
    public async Task<IActionResult> Evidence(
        string id,
        [FromQuery] int limit,
        CancellationToken cancellationToken)
    {
        ProjectRecord? project = await ResolveProjectAsync(id, cancellationToken);
        return project is null
            ? NotFound()
            : Ok(await store.ListEvidenceAsync(project.Id, limit <= 0 ? 250 : limit, cancellationToken));
    }

    [HttpGet("{id}/events")]
    public async Task<IActionResult> Events(
        string id,
        [FromQuery] int limit,
        CancellationToken cancellationToken)
    {
        ProjectRecord? project = await ResolveProjectAsync(id, cancellationToken);
        return project is null
            ? NotFound()
            : Ok(await store.ListRecentEventsAsync(project.Id, limit <= 0 ? 100 : limit, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        ProjectRecord project = await store.CreateProjectAsync(request, Actor, cancellationToken);
        await NotifyAsync("project", project.Id, "created", cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = project.Id }, project);
    }

    [HttpPatch("{id}")]
    public async Task<IActionResult> Update(
        string id,
        [FromBody] UpdateProjectRequest request,
        CancellationToken cancellationToken)
    {
        ProjectRecord? project = await ResolveProjectAsync(id, cancellationToken);
        if (project is null) return NotFound();
        ProjectRecord? updated = await store.UpdateProjectAsync(project.Id, request, Actor, cancellationToken);
        await NotifyAsync("project", project.Id, "updated", cancellationToken);
        return Ok(updated);
    }

    [HttpPost("{id}/work-items")]
    public async Task<IActionResult> CreateWorkItem(
        string id,
        [FromBody] CreateWorkItemRequest request,
        CancellationToken cancellationToken)
    {
        ProjectRecord? project = await ResolveProjectAsync(id, cancellationToken);
        if (project is null) return NotFound();
        WorkItemRecord item = await store.CreateWorkItemAsync(project.Id, request, Actor, cancellationToken);
        await NotifyAsync("work-item", project.Id, "created", cancellationToken);
        return Created($"/api/work-items/{item.Id}", item);
    }

    [HttpPost("{id}/relationships")]
    public async Task<IActionResult> CreateRelationship(
        string id,
        [FromBody] CreateRelationshipRequest request,
        CancellationToken cancellationToken)
    {
        ProjectRecord? project = await ResolveProjectAsync(id, cancellationToken);
        if (project is null) return NotFound();
        RelationshipRecord relationship = await store.CreateRelationshipAsync(
            project.Id, request, Actor, cancellationToken);
        await NotifyAsync("relationship", project.Id, "created", cancellationToken);
        return Ok(relationship);
    }

    private async Task<ProjectRecord?> ResolveProjectAsync(string id, CancellationToken cancellationToken) =>
        await store.GetProjectAsync(id, cancellationToken)
        ?? await store.GetProjectBySlugAsync(id, cancellationToken);

    private Task NotifyAsync(string scope, string projectId, string action, CancellationToken cancellationToken) =>
        hub.Clients.All.SendAsync("EphemerisChanged", new { scope, projectId, action }, cancellationToken);
}
