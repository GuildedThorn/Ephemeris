using Ephemeris.Indexing;
using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedOnly")]
[Route("api/system")]
public sealed class SystemController(
    EphemerisStore store,
    IndexCoordinator coordinator,
    IndexingWorker worker,
    LlmProviderRouter llm,
    LlmSettingsStore llmSettings,
    EphemerisPaths paths,
    IConfiguration configuration,
    IHubContext<RealtimeHub> hub) : ControllerBase
{
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken) => Ok(new
    {
        product = "Ephemeris",
        version = typeof(SystemController).Assembly.GetName().Version?.ToString() ?? "dev",
        database = store.DatabasePath,
        index = coordinator.Snapshot(),
        lastIndexRun = await store.GetLatestIndexRunAsync(cancellationToken),
        llmAvailable = llm.Available,
        llmProvider = llm.Describe(),
        sources = new
        {
            vaultRoot = EphemerisPaths.ExpandPath(configuration["Sources:Vault:Root"]),
            vaultFolders = new[]
            {
                configuration["Sources:Vault:ProjectsFolder"] ?? "07 Projects",
                configuration["Sources:Vault:ImprovementsFolder"] ?? "08 Improvements",
            },
            gitRepositories = configuration.GetSection("Sources:Git:Repositories")
                .GetChildren()
                .Select(section => EphemerisPaths.ExpandPath(section["Path"]) ?? section["Path"])
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToArray(),
            githubEnabled = configuration.GetValue("Sources:GitHub:Enabled", false),
        },
        integrationDescriptor = Path.Combine(paths.DataDirectory, "integration.json"),
        generatedAt = DateTimeOffset.UtcNow,
    });

    [HttpPost("index")]
    public IActionResult RequestIndex()
    {
        bool queued = worker.Request("manual");
        return Accepted(new { queued, status = coordinator.Snapshot() });
    }

    [HttpGet("llm")]
    public IActionResult GetLlmProvider() => Ok(llm.Describe());

    [HttpPut("llm")]
    public async Task<IActionResult> UpdateLlmProvider(
        [FromBody] UpdateLlmProviderRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            llmSettings.Save(request);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        LlmProviderDescriptor descriptor = llm.Describe();
        await hub.Clients.All.SendAsync("EphemerisChanged", new
        {
            scope = "llm-provider",
            action = "updated",
        }, cancellationToken);
        return Ok(descriptor);
    }

    [HttpPost("llm/test")]
    public async Task<IActionResult> TestLlmProvider(CancellationToken cancellationToken) =>
        Ok(await llm.CheckAsync(cancellationToken));
}
