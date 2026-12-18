using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Controllers;

public sealed record RejectProposalRequest(string? Message);

[ApiController]
[Authorize(Policy = "PrivilegedOnly")]
[Route("api/proposals")]
public sealed class ProposalsController(
    EphemerisStore store,
    ProposalService proposals,
    IHubContext<RealtimeHub> hub) : ControllerBase
{
    private string Actor => User.FindFirst("name")?.Value ?? "unknown";

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] ProposalStatus? status,
        [FromQuery] string? projectId,
        CancellationToken cancellationToken) =>
        Ok(await store.ListProposalsAsync(status, projectId, cancellationToken: cancellationToken));

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(string id, CancellationToken cancellationToken)
    {
        ProposalRecord? proposal = await store.GetProposalAsync(id, cancellationToken);
        return proposal is null ? NotFound() : Ok(proposal);
    }

    [HttpPost("{id}/accept")]
    public async Task<IActionResult> Accept(string id, CancellationToken cancellationToken)
    {
        ProposalReviewResult result = await proposals.AcceptAsync(id, Actor, cancellationToken);
        if (result.Proposal is null) return NotFound(result);
        await NotifyAsync(result.Proposal, "accepted", cancellationToken);
        return result.Success ? Ok(result) : Conflict(result);
    }

    [HttpPost("{id}/reject")]
    public async Task<IActionResult> Reject(
        string id,
        [FromBody] RejectProposalRequest? request,
        CancellationToken cancellationToken)
    {
        ProposalReviewResult result = await proposals.RejectAsync(
            id, Actor, request?.Message, cancellationToken);
        if (result.Proposal is null) return NotFound(result);
        await NotifyAsync(result.Proposal, "rejected", cancellationToken);
        return result.Success ? Ok(result) : Conflict(result);
    }

    private Task NotifyAsync(ProposalRecord proposal, string action, CancellationToken cancellationToken) =>
        hub.Clients.All.SendAsync("EphemerisChanged", new
        {
            scope = "proposal",
            projectId = proposal.ProjectId,
            proposalId = proposal.Id,
            action,
        }, cancellationToken);
}
