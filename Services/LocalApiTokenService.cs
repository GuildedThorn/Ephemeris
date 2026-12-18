using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ephemeris.Services;

public sealed class LocalApiTokenService
{
    private readonly string _token;

    public LocalApiTokenService(EphemerisPaths paths, IConfiguration configuration)
    {
        _token = paths.GetOrCreateSecret(
            configuration, "LocalApi:Token", "local-api.token", 32);
        string baseUrl = configuration["LocalApi:BaseUrl"] ?? "http://127.0.0.1:5232";
        string descriptorPath = Path.Combine(paths.DataDirectory, "integration.json");
        var descriptor = new
        {
            product = "Ephemeris",
            apiVersion = 1,
            baseUrl,
            mcpUrl = baseUrl.TrimEnd('/') + "/mcp",
            token = _token,
            generatedAt = DateTimeOffset.UtcNow,
        };
        File.WriteAllText(descriptorPath,
            JsonSerializer.Serialize(descriptor, new JsonSerializerOptions { WriteIndented = true })
            + Environment.NewLine);
        EphemerisPaths.HardenFile(descriptorPath);
    }

    public bool Authorize(HttpRequest request)
    {
        string? supplied = null;
        if (request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            supplied = request.Headers.Authorization.ToString()[7..].Trim();
        if (string.IsNullOrWhiteSpace(supplied))
            supplied = request.Headers["X-Ephemeris-Token"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(supplied)) return false;
        byte[] expected = Encoding.UTF8.GetBytes(_token);
        byte[] actual = Encoding.UTF8.GetBytes(supplied);
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
