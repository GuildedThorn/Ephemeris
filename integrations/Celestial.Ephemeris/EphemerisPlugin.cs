using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using VrBrain.Kernel;
using VrBrain.Plugins;
using VrBrain.Plugins.Workspace;

namespace Celestial.Ephemeris;

public sealed class EphemerisPlugin : RuntimePlugin
{
    private EphemerisClient? _client;
    private IDisposable? _registration;

    public override PluginManifest Manifest { get; } = new()
    {
        Id = new PluginId("celestial.integration.ephemeris"),
        Name = "Ephemeris project systems",
        Version = new Version(1, 0, 0),
        Origin = PluginOrigin.External,
        StartupPhase = 125,
        Critical = false,
        Permissions = PluginPermission.RenderScene
            | PluginPermission.NetworkClient
            | PluginPermission.ReadUserFiles
            | PluginPermission.ReadSecrets,
        Dependencies =
        [
            new PluginDependency(PluginIds.Workspace),
        ],
        Requires = new HashSet<CapabilityId>
        {
            PluginCapabilities.Workspace,
        },
        Description =
            "Read-only project-system visualization backed by the local "
            + "Ephemeris evidence graph.",
    };

    public override ValueTask ConfigureAsync(
        PluginContext context,
        CancellationToken cancellationToken)
    {
        Initialize(context);
        _client = EphemerisClient.Load(context.Config);
        IWorkspaceManager workspace = context.Require<IWorkspaceManager>(
            PluginCapabilities.Workspace);
        _registration = workspace.Register(
            Manifest.Id,
            new Provider(_client));
        return ValueTask.CompletedTask;
    }

    public override ValueTask StopAsync(CancellationToken cancellationToken)
    {
        _registration?.Dispose();
        _registration = null;
        _client?.Dispose();
        _client = null;
        return ValueTask.CompletedTask;
    }

    private sealed class Provider(EphemerisClient client)
        : IWorkspaceSurfaceProvider
    {
        public WorkspaceSurfaceDescriptor Descriptor { get; } = new(
            "intelligence.ephemeris",
            "Ephemeris",
            "Intelligence",
            24);

        public Control CreateSurface() => new EphemerisSurface(client);
    }
}
