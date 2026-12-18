using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedOnly")]
[Route("api/pulse")]
public sealed class PulseController(
    PulseService pulse,
    IHubContext<RealtimeHub> hub) : ControllerBase
{
    private string Actor => User.FindFirst("name")?.Value ?? "unknown";

    [HttpGet]
    public async Task<IActionResult> Dashboard(CancellationToken cancellationToken) =>
        Ok(await pulse.DashboardAsync(Actor, cancellationToken));

    [HttpPost("plan")]
    [EnableRateLimiting("intelligence")]
    public async Task<IActionResult> Plan(
        [FromBody] PulsePlanRequest request,
        CancellationToken cancellationToken) =>
        await Execute(async () =>
        {
            PulsePlanRecord plan = await pulse.PlanAsync(request, Actor, cancellationToken);
            await NotifyAsync("plan", null, cancellationToken);
            return Ok(plan);
        });

    [HttpGet("sessions/{id}")]
    public async Task<IActionResult> Session(string id, CancellationToken cancellationToken)
    {
        PulseSessionDetail? session = await pulse.GetSessionAsync(id, Actor, cancellationToken);
        return session is null ? NotFound() : Ok(session);
    }

    [HttpPost("sessions")]
    [EnableRateLimiting("intelligence")]
    public async Task<IActionResult> Start(
        [FromBody] PulseStartRequest request,
        CancellationToken cancellationToken) =>
        await Execute(async () =>
        {
            PulseSessionDetail session = await pulse.StartAsync(request, Actor, cancellationToken);
            await NotifyAsync("started", session.Session.Id, cancellationToken);
            return CreatedAtAction(nameof(Session), new { id = session.Session.Id }, session);
        });

    [HttpPost("sessions/{id}/entries")]
    public async Task<IActionResult> Log(
        string id,
        [FromBody] PulseEntryRequest request,
        CancellationToken cancellationToken) =>
        await Execute(async () =>
        {
            PulseEntryRecord entry = await pulse.LogAsync(id, request, Actor, cancellationToken);
            await NotifyAsync("logged", id, cancellationToken);
            return Ok(entry);
        });

    [HttpPost("sessions/{id}/pause")]
    public Task<IActionResult> Pause(string id, CancellationToken cancellationToken) =>
        SessionAction(id, "paused", () => pulse.PauseAsync(id, Actor, cancellationToken), cancellationToken);

    [HttpPost("sessions/{id}/resume")]
    public Task<IActionResult> Resume(string id, CancellationToken cancellationToken) =>
        SessionAction(id, "resumed", () => pulse.ResumeAsync(id, Actor, cancellationToken), cancellationToken);

    [HttpPost("sessions/{id}/complete")]
    [EnableRateLimiting("intelligence")]
    public async Task<IActionResult> Complete(
        string id,
        [FromBody] PulseCompleteRequest request,
        CancellationToken cancellationToken) =>
        await Execute(async () =>
        {
            PulseCompletionResult result = await pulse.CompleteAsync(id, request, Actor, cancellationToken);
            await NotifyAsync("completed", id, cancellationToken);
            return Ok(result);
        });

    [HttpPost("sessions/{id}/abandon")]
    public async Task<IActionResult> Abandon(
        string id,
        [FromBody] PulseAbandonRequest request,
        CancellationToken cancellationToken) =>
        await Execute(async () =>
        {
            PulseSessionDetail session = await pulse.AbandonAsync(id, request, Actor, cancellationToken);
            await NotifyAsync("abandoned", id, cancellationToken);
            return Ok(session);
        });

    private async Task<IActionResult> SessionAction(
        string id,
        string action,
        Func<Task<PulseSessionDetail>> operation,
        CancellationToken cancellationToken) =>
        await Execute(async () =>
        {
            PulseSessionDetail session = await operation();
            await NotifyAsync(action, id, cancellationToken);
            return Ok(session);
        });

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> operation)
    {
        try
        {
            return await operation();
        }
        catch (KeyNotFoundException exception)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: exception.Message);
        }
    }

    private Task NotifyAsync(string action, string? sessionId, CancellationToken cancellationToken) =>
        hub.Clients.All.SendAsync("PulseChanged", new
        {
            scope = "pulse",
            action,
            sessionId,
        }, cancellationToken);
}
