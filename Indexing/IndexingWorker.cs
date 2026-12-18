using System.Threading.Channels;
using Ephemeris.Services;

namespace Ephemeris.Indexing;

public sealed class IndexingWorker(
    IndexCoordinator coordinator,
    IConfiguration configuration,
    ILogger<IndexingWorker> logger) : BackgroundService
{
    private readonly Channel<string> _triggers = Channel.CreateBounded<string>(
        new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
    private FileSystemWatcher? _watcher;

    public bool Request(string trigger) => _triggers.Writer.TryWrite(trigger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Indexing:Enabled", true)) return;
        ConfigureWatcher();
        _triggers.Writer.TryWrite("startup");
        int intervalMinutes = Math.Clamp(configuration.GetValue("Indexing:IntervalMinutes", 5), 1, 1_440);
        Task scheduler = ScheduleAsync(TimeSpan.FromMinutes(intervalMinutes), stoppingToken);

        try
        {
            await foreach (string trigger in _triggers.Reader.ReadAllAsync(stoppingToken))
            {
                // Coalesce bursty editor/file-system activity before indexing.
                if (trigger == "vault-change")
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    while (_triggers.Reader.TryRead(out _)) { }
                }
                await coordinator.RunAsync(trigger, stoppingToken);
            }
        }
        finally
        {
            try { await scheduler; }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        }
    }

    private async Task ScheduleAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(cancellationToken))
            _triggers.Writer.TryWrite("scheduled");
    }

    public override void Dispose()
    {
        _watcher?.Dispose();
        base.Dispose();
    }

    private void ConfigureWatcher()
    {
        if (!configuration.GetValue("Sources:Vault:Watch", true)) return;
        string? root = EphemerisPaths.ExpandPath(configuration["Sources:Vault:Root"]);
        if (root is null)
        {
            string conventional = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Documents", "knowledge-base");
            if (Directory.Exists(conventional)) root = conventional;
        }
        if (root is null || !Directory.Exists(root)) return;

        try
        {
            _watcher = new FileSystemWatcher(root, "*.md")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnChanged;
            _watcher.Created += OnChanged;
            _watcher.Deleted += OnChanged;
            _watcher.Renamed += OnChanged;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Vault watcher unavailable for {VaultRoot}", root);
        }
    }

    private void OnChanged(object? sender, FileSystemEventArgs args) =>
        _triggers.Writer.TryWrite("vault-change");
}
