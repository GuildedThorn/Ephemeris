using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Ephemeris.Tests.Integration;

// Every integration test boots the real middleware/controller pipeline against
// a private SQLite database. No Docker daemon or external service is required.
public sealed class AuthApiFixture : IAsyncLifetime
{
    public string RootPath { get; } = Path.Combine(
        Path.GetTempPath(), "ephemeris-tests-" + Guid.NewGuid().ToString("N"));
    public string DataPath => Path.Combine(RootPath, "data");
    public string VaultPath => Path.Combine(RootPath, "vault");
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(DataPath);
        Directory.CreateDirectory(Path.Combine(VaultPath, "07 Projects"));
        Directory.CreateDirectory(Path.Combine(VaultPath, "08 Improvements"));

        var values = new Dictionary<string, string?>
        {
            ["Ephemeris:DataDirectory"] = DataPath,
            ["Sources:Vault:Root"] = VaultPath,
            ["Indexing:Enabled"] = "false",
            ["WriteBack:Enabled"] = "true",
            ["Jwt:Key"] = Convert.ToBase64String(
                Encoding.UTF8.GetBytes("integration-test-signing-key-32bytes!!")),
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
            ["Loki:Uri"] = string.Empty,
        };
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(values));
        });

        _ = Factory.Services;
        return Task.CompletedTask;
    }

    public HttpClient NewClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = true,
        AllowAutoRedirect = false,
    });

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(RootPath)) Directory.Delete(RootPath, recursive: true);
    }
}

[CollectionDefinition("auth-api")]
public sealed class AuthApiCollection : ICollectionFixture<AuthApiFixture> { }
