using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedOnly")]
[Route("api/work-items")]
public sealed class WorkItemsController(
    EphemerisStore store,
    IHubContext<RealtimeHub> hub) : ControllerBase
{
    private string Actor => User.FindFirst("name")?.Value ?? "unknown";

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
    {
        WorkItemRecord? item = await store.GetWorkItemAsync(id, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPatch("{id}")]
    public async Task<IActionResult> Update(
        string id,
        [FromBody] UpdateWorkItemRequest request,
        CancellationToken cancellationToken)
    {
        WorkItemRecord? item = await store.UpdateWorkItemAsync(id, request, Actor, cancellationToken);
        if (item is null) return NotFound();
        await hub.Clients.All.SendAsync("EphemerisChanged", new
        {
            scope = "work-item",
            projectId = item.ProjectId,
            action = "updated",
        }, cancellationToken);
        return Ok(item);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        WorkItemRecord? item = await store.GetWorkItemAsync(id, cancellationToken);
        if (item is null) return NotFound();
        if (!await store.DeleteWorkItemAsync(id, Actor, cancellationToken)) return NotFound();
        await hub.Clients.All.SendAsync("EphemerisChanged", new
        {
            scope = "work-item",
            projectId = item.ProjectId,
            action = "deleted",
        }, cancellationToken);
        return NoContent();
    }
}
