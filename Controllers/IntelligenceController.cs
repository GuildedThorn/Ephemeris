using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedOnly")]
[EnableRateLimiting("intelligence")]
[Route("api/projects/{projectId}/intelligence")]
public sealed class IntelligenceController(
    ProjectIntelligenceService intelligence,
    IHubContext<RealtimeHub> hub) : ControllerBase
{
    private string Actor => User.FindFirst("name")?.Value ?? "unknown";

    [HttpPost("brief")]
    public Task<IActionResult> Brief(
        string projectId,
        [FromBody] IntelligenceOperationRequest request,
        CancellationToken cancellationToken) =>
        Run(projectId, "brief", request, cancellationToken);

    [HttpPost("plan")]
    public Task<IActionResult> Plan(
        string projectId,
        [FromBody] IntelligenceOperationRequest request,
        CancellationToken cancellationToken) =>
        Run(projectId, "plan", request, cancellationToken);

    [HttpPost("reconcile")]
    public Task<IActionResult> Reconcile(
        string projectId,
        [FromBody] IntelligenceOperationRequest request,
        CancellationToken cancellationToken) =>
        Run(projectId, "reconcile", request, cancellationToken);

    [HttpPost("next-actions")]
    public Task<IActionResult> NextActions(
        string projectId,
        [FromBody] IntelligenceOperationRequest request,
        CancellationToken cancellationToken) =>
        Run(projectId, "next-actions", request, cancellationToken);

    [HttpPost("context-package")]
    public Task<IActionResult> ContextPackage(
        string projectId,
        [FromBody] IntelligenceOperationRequest request,
        CancellationToken cancellationToken) =>
        Run(projectId, "context-package", request, cancellationToken);

    [HttpPost("decisions")]
    public async Task<IActionResult> RecordDecision(
        string projectId,
        [FromBody] DecisionRequest request,
        CancellationToken cancellationToken)
    {
        WorkItemRecord? result = await intelligence.RecordDecisionAsync(
            projectId, request, Actor, cancellationToken);
        if (result is null) return NotFound();
        await hub.Clients.All.SendAsync("EphemerisChanged", new
        {
            scope = "decision",
            projectId = result.ProjectId,
            action = "created",
        }, cancellationToken);
        return Ok(result);
    }

    private async Task<IActionResult> Run(
        string projectId,
        string operation,
        IntelligenceOperationRequest request,
        CancellationToken cancellationToken)
    {
        IntelligenceResult? result = operation switch
        {
            "brief" => await intelligence.BriefAsync(projectId, request.Instruction, Actor, cancellationToken),
            "plan" => await intelligence.PlanAsync(
                projectId, request.Instruction, Actor, request.CreateProposal,
                cancellationToken, request.AppendFeatureCandidates),
            "reconcile" => await intelligence.ReconcileAsync(projectId, request.Instruction, Actor, request.CreateProposal, cancellationToken),
            "next-actions" => await intelligence.NextActionsAsync(projectId, request.Instruction, Actor, cancellationToken),
            "context-package" => await intelligence.ContextPackageAsync(projectId, request.Instruction, Actor, cancellationToken),
            _ => null,
        };
        if (result is null) return NotFound();
        await hub.Clients.All.SendAsync("EphemerisChanged", new
        {
            scope = "intelligence",
            projectId = result.ProjectId,
            action = operation,
            proposalId = result.Proposal?.Id,
        }, cancellationToken);
        return Ok(result);
    }
}
