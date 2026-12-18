using Ephemeris.Models;
using Ephemeris.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ephemeris.Tests;

public sealed class LlmProviderTests
{
    [Fact]
    public void SettingsStoreAppliesCliDefaultsAndPersistsSelection()
    {
        using var environment = new ProviderEnvironment();

        LlmRuntimeSettings saved = environment.Settings.Save(new UpdateLlmProviderRequest
        {
            Provider = "claude",
        });

        Assert.Equal("sonnet", saved.Model);
        var reloaded = new LlmSettingsStore(environment.Paths, environment.Configuration);
        Assert.Equal(saved, reloaded.Current);
        Assert.Equal("saved", reloaded.Source);

        LlmRuntimeSettings codex = reloaded.Save(new UpdateLlmProviderRequest
        {
            Provider = "codex",
        });
        Assert.Equal("gpt-5.6-sol", codex.Model);
    }

    [Theory]
    [InlineData("http://example.com:11434")]
    [InlineData("file:///tmp/ollama")]
    [InlineData("http://user@127.0.0.1:11434")]
    public void SettingsStoreRejectsNonLoopbackOrCredentialedOllamaEndpoints(string endpoint)
    {
        using var environment = new ProviderEnvironment();

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            environment.Settings.Save(new UpdateLlmProviderRequest
            {
                Provider = "ollama",
                Model = "local-model",
                Endpoint = endpoint,
            }));

        Assert.Contains("loopback", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ClaudeCompletionUsesOneTurnWithToolsAndPersistenceDisabled()
    {
        using var environment = new ProviderEnvironment();
        environment.Settings.Save(new UpdateLlmProviderRequest
        {
            Provider = "claude",
            Model = "sonnet",
        });
        var runner = new FakeCommandRunner(new LlmCommandResult(
            0,
            """{"result":"## Candidate features","usage":{"input_tokens":12,"output_tokens":5}}""",
            string.Empty,
            false));
        LlmProviderRouter router = environment.CreateRouter(runner);

        LlmCompletion? completion = await router.CompleteAsync(
            "System instructions", "Project context", CancellationToken.None);

        Assert.NotNull(completion);
        Assert.Equal("claude-cli", completion.Provider);
        Assert.Equal("## Candidate features", completion.Content);
        Assert.Equal(12, completion.InputTokens);
        Assert.Contains("--safe-mode", runner.Arguments);
        Assert.Contains("--strict-mcp-config", runner.Arguments);
        Assert.Contains("--no-session-persistence", runner.Arguments);
        Assert.Equal(string.Empty, runner.Arguments[runner.Arguments.IndexOf("--tools") + 1]);
        Assert.Equal("Project context", runner.StandardInput);
    }

    [Fact]
    public async Task CodexCompletionUsesEphemeralReadOnlyJsonExecution()
    {
        using var environment = new ProviderEnvironment();
        environment.Settings.Save(new UpdateLlmProviderRequest
        {
            Provider = "codex",
            Model = "gpt-5.6-sol",
        });
        const string events = """
            {"type":"item.completed","item":{"type":"agent_message","text":"## Candidate features"}}
            {"type":"turn.completed","usage":{"input_tokens":14,"output_tokens":6}}
            """;
        var runner = new FakeCommandRunner(new LlmCommandResult(0, events, string.Empty, false));
        LlmProviderRouter router = environment.CreateRouter(runner);

        LlmCompletion? completion = await router.CompleteAsync(
            "System instructions", "Project context", CancellationToken.None);

        Assert.NotNull(completion);
        Assert.Equal("codex-cli", completion.Provider);
        Assert.Equal("## Candidate features", completion.Content);
        Assert.Equal(14, completion.InputTokens);
        Assert.Contains("--ephemeral", runner.Arguments);
        Assert.Contains("--strict-config", runner.Arguments);
        Assert.Contains("--ignore-user-config", runner.Arguments);
        Assert.Contains("--ignore-rules", runner.Arguments);
        AssertConfig(runner.Arguments, "approval_policy=\"never\"");
        AssertConfig(runner.Arguments, "web_search=\"disabled\"");
        AssertConfig(runner.Arguments, "features.shell_tool=false");
        AssertConfig(runner.Arguments, "features.unified_exec=false");
        AssertConfig(runner.Arguments, "features.multi_agent=false");
        AssertConfig(runner.Arguments, "features.apps=false");
        int sandbox = runner.Arguments.IndexOf("--sandbox");
        Assert.True(sandbox >= 0);
        Assert.Equal("read-only", runner.Arguments[sandbox + 1]);
        Assert.Contains("Do not inspect the filesystem", runner.StandardInput);
        Assert.Contains("Project context", runner.StandardInput);
    }

    [Fact]
    public async Task OllamaUsesLoopbackOpenAiCompatibilityWithoutAuthorization()
    {
        using var environment = new ProviderEnvironment();
        environment.Settings.Save(new UpdateLlmProviderRequest
        {
            Provider = "ollama",
            Model = "local-model",
            Endpoint = "http://127.0.0.1:11434",
        });
        var handler = new RecordingHandler();
        LlmProviderRouter router = environment.CreateRouter(
            new FakeCommandRunner(new LlmCommandResult(
                1, string.Empty, string.Empty, false)),
            handler);

        LlmProviderHealth health = await router.CheckAsync(CancellationToken.None);
        LlmCompletion? completion = await router.CompleteAsync(
            "System instructions", "Project context", CancellationToken.None);

        Assert.True(health.Success);
        Assert.NotNull(completion);
        Assert.Equal("ollama", completion.Provider);
        Assert.Equal("## Local result", completion.Content);
        Assert.Collection(handler.Requests,
            request =>
            {
                Assert.Equal("/v1/models", request.Path);
                Assert.Null(request.Authorization);
            },
            request =>
            {
                Assert.Equal("/v1/chat/completions", request.Path);
                Assert.Null(request.Authorization);
                Assert.Contains("\"model\":\"local-model\"", request.Body);
                Assert.Contains("Project context", request.Body);
            });
    }

    [Fact]
    public async Task CliConnectionCheckUsesProviderAuthenticationStatus()
    {
        using var environment = new ProviderEnvironment();
        environment.Settings.Save(new UpdateLlmProviderRequest { Provider = "codex" });
        var runner = new FakeCommandRunner(new LlmCommandResult(0, "Logged in", string.Empty, false));
        LlmProviderRouter router = environment.CreateRouter(runner);

        LlmProviderHealth health = await router.CheckAsync(CancellationToken.None);

        Assert.True(health.Success);
        Assert.Equal("codex", runner.Executable);
        Assert.Equal(["login", "status"], runner.Arguments);
    }

    private static void AssertConfig(IReadOnlyList<string> arguments, string expected)
    {
        for (int index = 0; index < arguments.Count - 1; index++)
        {
            if (arguments[index] == "--config" && arguments[index + 1] == expected) return;
        }
        Assert.Fail($"Missing Codex configuration override: {expected}");
    }

    private sealed class ProviderEnvironment : IDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(), $"ephemeris-provider-tests-{Guid.NewGuid():N}");

        public ProviderEnvironment()
        {
            Configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Ephemeris:DataDirectory"] = _directory,
                })
                .Build();
            Paths = new EphemerisPaths(Configuration);
            Settings = new LlmSettingsStore(Paths, Configuration);
        }

        public IConfiguration Configuration { get; }
        public EphemerisPaths Paths { get; }
        public LlmSettingsStore Settings { get; }

        public LlmProviderRouter CreateRouter(
            ILlmCommandRunner runner,
            HttpMessageHandler? handler = null) => new(
            new StaticHttpClientFactory(handler),
            Configuration,
            Settings,
            runner,
            NullLogger<LlmProviderRouter>.Instance);

        public void Dispose()
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class FakeCommandRunner(LlmCommandResult result) : ILlmCommandRunner
    {
        public string Executable { get; private set; } = string.Empty;
        public List<string> Arguments { get; private set; } = [];
        public string StandardInput { get; private set; } = string.Empty;

        public bool IsAvailable(string executable) => true;

        public Task<LlmCommandResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string standardInput,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            Executable = executable;
            Arguments = [.. arguments];
            StandardInput = standardInput;
            return Task.FromResult(result);
        }
    }

    private sealed class StaticHttpClientFactory(HttpMessageHandler? handler = null)
        : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler = handler ?? new HttpClientHandler();

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private sealed record CapturedRequest(string Path, string? Authorization, string Body);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            Requests.Add(new CapturedRequest(
                path,
                request.Headers.Authorization?.ToString(),
                body));

            string json = path.EndsWith("/models", StringComparison.Ordinal)
                ? """{"data":[{"id":"local-model"}]}"""
                : """{"choices":[{"message":{"content":"## Local result"}}],"usage":{"prompt_tokens":9,"completion_tokens":3}}""";
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json),
            };
        }
    }
}
