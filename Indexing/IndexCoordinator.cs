using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Indexing;

public sealed record IndexCoordinatorSnapshot(
    bool Running,
    string? RunId,
    string Status,
    DateTimeOffset? StartedAt);

public sealed class IndexCoordinator(
    EphemerisStore store,
    VaultIndexer vault,
    GitRepositoryIndexer git,
    GitHubIndexer github,
    IHubContext<RealtimeHub> hub,
    ILogger<IndexCoordinator> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IndexCoordinatorSnapshot _snapshot = new(false, null, "idle", null);

    public IndexCoordinatorSnapshot Snapshot() => Volatile.Read(ref _snapshot);

    public async Task<IndexRunRecord> RunAsync(
        string trigger,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        string id = Guid.NewGuid().ToString("N");
        DateTimeOffset started = DateTimeOffset.UtcNow;
        _snapshot = new IndexCoordinatorSnapshot(true, id, "indexing", started);
        var run = new IndexRunRecord
        {
            Id = id,
            Trigger = trigger,
            Status = "running",
            StartedAt = started,
        };
        try
        {
            await store.InsertIndexRunAsync(run, cancellationToken);
            await hub.Clients.All.SendAsync("IndexStateChanged", _snapshot, cancellationToken);

            IndexingStats stats = await vault.IndexAsync(cancellationToken);
            stats = stats.Merge(await git.IndexAsync(cancellationToken));
            stats = stats.Merge(await github.IndexAsync(cancellationToken));
            run = run with
            {
                Status = stats.Warnings.Count == 0 ? "complete" : "complete-with-warnings",
                ProjectsSeen = stats.ProjectsSeen,
                DocumentsSeen = stats.DocumentsSeen,
                RepositoriesSeen = stats.RepositoriesSeen,
                EvidenceChanged = stats.EvidenceChanged,
                Warnings = stats.Warnings,
                FinishedAt = DateTimeOffset.UtcNow,
            };
            await store.UpdateIndexRunAsync(run, cancellationToken);
            _snapshot = new IndexCoordinatorSnapshot(false, id, run.Status, started);
            await hub.Clients.All.SendAsync("IndexCompleted", run, cancellationToken);
            await hub.Clients.All.SendAsync("EphemerisChanged", new
            {
                scope = "index",
                runId = id,
                changed = stats.EvidenceChanged,
            }, cancellationToken);
            return run;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            run = run with { Status = "cancelled", FinishedAt = DateTimeOffset.UtcNow };
            await store.UpdateIndexRunAsync(run, CancellationToken.None);
            _snapshot = new IndexCoordinatorSnapshot(false, id, "cancelled", started);
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Ephemeris index run {RunId} failed", id);
            run = run with
            {
                Status = "failed",
                Warnings = [exception.GetBaseException().Message],
                FinishedAt = DateTimeOffset.UtcNow,
            };
            await store.UpdateIndexRunAsync(run, CancellationToken.None);
            _snapshot = new IndexCoordinatorSnapshot(false, id, "failed", started);
            await hub.Clients.All.SendAsync("IndexCompleted", run, CancellationToken.None);
            return run;
        }
        finally
        {
            _gate.Release();
        }
    }
}
