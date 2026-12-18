using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VrBrain.Kernel;

namespace Celestial.Ephemeris;

internal sealed class EphemerisClient : IDisposable
{
    private const int MaximumResponseBytes = 8 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        MaxDepth = 48,
    };
    private readonly HttpClient _http;

    private EphemerisClient(Uri endpoint, string token)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.GZip
                | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        _http = new HttpClient(handler)
        {
            BaseAddress = endpoint,
            Timeout = TimeSpan.FromSeconds(12),
        };
        _http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Celestial-Ephemeris/1.0");
    }

    public static EphemerisClient Load(IConfigStore config)
    {
        string conventional = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "ephemeris",
            "integration.json");
        string descriptorPath = config.Ensure(
            "ephemeris",
            "integration_descriptor",
            Environment.GetEnvironmentVariable(
                "EPHEMERIS_INTEGRATION_DESCRIPTOR") ?? conventional);
        descriptorPath = Path.GetFullPath(descriptorPath);
        var info = new FileInfo(descriptorPath);
        if (!info.Exists || info.Length is <= 0 or > 64 * 1024)
            throw new InvalidDataException(
                "Ephemeris integration descriptor is absent or invalid. "
                + $"Expected {descriptorPath}.");
        if (info.LinkTarget != null)
            throw new InvalidDataException(
                "Ephemeris integration descriptor may not be a symlink.");

        IntegrationDescriptor? descriptor = JsonSerializer.Deserialize<
            IntegrationDescriptor>(File.ReadAllBytes(descriptorPath), Json);
        if (descriptor == null)
            throw new InvalidDataException(
                "Ephemeris integration descriptor is empty.");
        if (!Uri.TryCreate(
                descriptor.BaseUrl?.TrimEnd('/') + "/",
                UriKind.Absolute,
                out Uri? endpoint)
            || !endpoint.IsLoopback
            || endpoint.Scheme is not ("http" or "https"))
            throw new InvalidDataException(
                "Ephemeris endpoint must be an HTTP(S) loopback address.");
        string token = descriptor.Token?.Trim() ?? "";
        if (token.Length is < 32 or > 512)
            throw new InvalidDataException(
                "Ephemeris integration token is invalid.");
        return new EphemerisClient(endpoint, token);
    }

    public Task<EphemerisSnapshot> SnapshotAsync(
        CancellationToken cancellationToken) =>
        GetAsync<EphemerisSnapshot>(
            "api/integrations/celestial/snapshot",
            cancellationToken);

    public Task<ProjectGraph> ProjectAsync(
        string projectId,
        CancellationToken cancellationToken) =>
        GetAsync<ProjectGraph>(
            "api/integrations/celestial/projects/"
                + Uri.EscapeDataString(projectId),
            cancellationToken);

    private async Task<T> GetAsync<T>(
        string path,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.GetAsync(
            path,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Ephemeris returned HTTP {(int)response.StatusCode}.");
        long? declared = response.Content.Headers.ContentLength;
        if (declared > MaximumResponseBytes)
            throw new InvalidDataException(
                "Ephemeris response exceeded the size limit.");
        await using Stream input = await response.Content.ReadAsStreamAsync(
            cancellationToken).ConfigureAwait(false);
        using var bounded = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (bounded.Length <= MaximumResponseBytes)
        {
            int read = await input.ReadAsync(
                buffer.AsMemory(0, (int)Math.Min(
                    buffer.Length,
                    MaximumResponseBytes + 1L - bounded.Length)),
                cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            await bounded.WriteAsync(
                buffer.AsMemory(0, read),
                cancellationToken).ConfigureAwait(false);
        }
        if (bounded.Length > MaximumResponseBytes)
            throw new InvalidDataException(
                "Ephemeris response exceeded the size limit.");
        bounded.Position = 0;
        return await JsonSerializer.DeserializeAsync<T>(
                   bounded,
                   Json,
                   cancellationToken).ConfigureAwait(false)
               ?? throw new InvalidDataException(
                   "Ephemeris returned an empty payload.");
    }

    public void Dispose() => _http.Dispose();

    private sealed record IntegrationDescriptor
    {
        public string? BaseUrl { get; init; }
        public string? Token { get; init; }
    }
}
