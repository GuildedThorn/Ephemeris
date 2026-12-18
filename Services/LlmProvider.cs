using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Ephemeris.Services;

public sealed record LlmCompletion(
    string Provider,
    string Model,
    string Content,
    int InputTokens,
    int OutputTokens);

public sealed record LlmProviderDescriptor(
    string Provider,
    string Model,
    string Endpoint,
    string Source,
    bool Available,
    string Detail);

public sealed record LlmProviderHealth(bool Success, string Message);

public interface ILlmProvider
{
    bool Available { get; }
    Task<LlmCompletion?> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken);
}

public sealed class LlmProviderRouter(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    LlmSettingsStore settingsStore,
    ILlmCommandRunner commandRunner,
    ILogger<LlmProviderRouter> logger) : ILlmProvider
{
    public bool Available => Describe().Available;

    public LlmProviderDescriptor Describe()
    {
        LlmRuntimeSettings settings = settingsStore.Current;
        string source = settingsStore.Source;
        return settings.Provider switch
        {
            "ollama" when string.IsNullOrWhiteSpace(settings.Model) =>
                new(settings.Provider, settings.Model, settings.Endpoint, source, false,
                    "Choose a local model before using Ollama."),
            "ollama" when !Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out _) =>
                new(settings.Provider, settings.Model, settings.Endpoint, source, false,
                    "The Ollama endpoint is invalid."),
            "ollama" => new(settings.Provider, settings.Model, settings.Endpoint, source, true,
                $"Ollama · {settings.Model}"),
            "claude" when !commandRunner.IsAvailable(ClaudeExecutable) =>
                new(settings.Provider, settings.Model, string.Empty, source, false,
                    $"Claude CLI was not found ({ClaudeExecutable})."),
            "claude" => new(settings.Provider, settings.Model, string.Empty, source, true,
                $"Claude CLI · {settings.Model}"),
            "codex" when !commandRunner.IsAvailable(CodexExecutable) =>
                new(settings.Provider, settings.Model, string.Empty, source, false,
                    $"Codex CLI was not found ({CodexExecutable})."),
            "codex" => new(settings.Provider, settings.Model, string.Empty, source, true,
                $"Codex CLI · {settings.Model}"),
            "openai-compatible" when Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out _)
                && !string.IsNullOrWhiteSpace(settings.Model) =>
                new(settings.Provider, settings.Model, settings.Endpoint, source, true,
                    $"Environment endpoint · {settings.Model}"),
            "openai-compatible" => new(settings.Provider, settings.Model, settings.Endpoint,
                source, false, "The environment endpoint or model is missing."),
            _ => new("disabled", string.Empty, string.Empty, source, false,
                "Deterministic fallback mode."),
        };
    }

    public async Task<LlmCompletion?> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        LlmRuntimeSettings settings = settingsStore.Current;
        try
        {
            return settings.Provider switch
            {
                "ollama" => await CompleteHttpAsync(
                    settings, "ollama", includeApiKey: false,
                    systemPrompt, userPrompt, cancellationToken),
                "claude" => await CompleteClaudeAsync(
                    settings, systemPrompt, userPrompt, cancellationToken),
                "codex" => await CompleteCodexAsync(
                    settings, systemPrompt, userPrompt, cancellationToken),
                "openai-compatible" => await CompleteHttpAsync(
                    settings, "openai-compatible", includeApiKey: true,
                    systemPrompt, userPrompt, cancellationToken),
                _ => null,
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException
            or TimeoutException or TaskCanceledException or JsonException
            or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "LLM provider {Provider} failed", settings.Provider);
            return null;
        }
    }

    public async Task<LlmProviderHealth> CheckAsync(CancellationToken cancellationToken)
    {
        LlmRuntimeSettings settings = settingsStore.Current;
        LlmProviderDescriptor descriptor = Describe();
        if (!descriptor.Available) return new(false, descriptor.Detail);
        try
        {
            return settings.Provider switch
            {
                "ollama" => await CheckHttpModelsAsync(
                    settings, includeApiKey: false, cancellationToken),
                "openai-compatible" => await CheckHttpModelsAsync(
                    settings, includeApiKey: true, cancellationToken),
                "claude" => await CheckCommandAsync(
                    ClaudeExecutable, ["auth", "status"], "Claude CLI is authenticated.",
                    cancellationToken),
                "codex" => await CheckCommandAsync(
                    CodexExecutable, ["login", "status"], "Codex CLI is authenticated.",
                    cancellationToken),
                _ => new(false, "No LLM provider is selected."),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException
            or TimeoutException or TaskCanceledException or JsonException
            or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return new(false, $"{ProviderLabel(settings.Provider)} check failed: {exception.Message}");
        }
    }

    private string ClaudeExecutable =>
        configuration["Llm:ClaudeExecutable"]?.Trim() is { Length: > 0 } value
            ? value : "claude";

    private string CodexExecutable =>
        configuration["Llm:CodexExecutable"]?.Trim() is { Length: > 0 } value
            ? value : "codex";

    private TimeSpan CompletionTimeout => TimeSpan.FromSeconds(Math.Clamp(
        configuration.GetValue("Llm:TimeoutSeconds", 120), 10, 600));

    private async Task<LlmCompletion?> CompleteHttpAsync(
        LlmRuntimeSettings settings,
        string provider,
        bool includeApiKey,
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.Model)
            || !Uri.TryCreate(NormalizeCompletionEndpoint(settings.Endpoint),
                UriKind.Absolute, out Uri? endpoint))
            return null;

        using HttpClient client = httpClientFactory.CreateClient(nameof(LlmProviderRouter));
        client.Timeout = CompletionTimeout;
        if (includeApiKey)
        {
            string? apiKey = configuration["Llm:ApiKey"]
                ?? Environment.GetEnvironmentVariable("EPHEMERIS_LLM_API_KEY");
            if (!string.IsNullOrWhiteSpace(apiKey))
                client.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }

        var payload = new
        {
            model = settings.Model,
            temperature = configuration.GetValue("Llm:Temperature", 0.15),
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8,
                "application/json"),
        };
        using HttpResponseMessage response = await client.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            string error = await ReadBoundedAsync(response.Content, 32_768, cancellationToken);
            logger.LogWarning("LLM request to {Provider} failed with {Status}: {Error}",
                provider, (int)response.StatusCode, error);
            return null;
        }

        string json = await ReadBoundedAsync(response.Content, 4 * 1024 * 1024, cancellationToken);
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        JsonElement root = document.RootElement;
        string content = root.GetProperty("choices")[0]
            .GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
        int inputTokens = 0;
        int outputTokens = 0;
        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            inputTokens = ReadInteger(usage, "prompt_tokens");
            outputTokens = ReadInteger(usage, "completion_tokens");
        }
        return string.IsNullOrWhiteSpace(content)
            ? null
            : new(provider, settings.Model, content.Trim(), inputTokens, outputTokens);
    }

    private async Task<LlmCompletion?> CompleteClaudeAsync(
        LlmRuntimeSettings settings,
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "-p",
            "Respond to the project request supplied on standard input. Return only the requested Markdown.",
            "--output-format", "json",
            "--system-prompt", systemPrompt,
            "--model", settings.Model,
            "--safe-mode",
            "--tools", string.Empty,
            "--strict-mcp-config",
            "--no-session-persistence",
            "--max-turns", "1",
            "--permission-mode", "plan",
            "--no-chrome",
        };
        LlmCommandResult result = await commandRunner.RunAsync(
            ClaudeExecutable, arguments, userPrompt, CompletionTimeout, cancellationToken);
        if (result.TimedOut || result.ExitCode != 0)
        {
            logger.LogWarning("Claude CLI failed with exit {ExitCode}: {Error}",
                result.ExitCode, BoundedError(result.StandardError));
            return null;
        }

        using JsonDocument document = JsonDocument.Parse(result.StandardOutput,
            new JsonDocumentOptions { MaxDepth = 64 });
        JsonElement root = document.RootElement;
        string content = root.TryGetProperty("result", out JsonElement response)
            ? response.GetString() ?? string.Empty : string.Empty;
        int inputTokens = 0;
        int outputTokens = 0;
        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            inputTokens = ReadInteger(usage, "input_tokens")
                + ReadInteger(usage, "cache_creation_input_tokens")
                + ReadInteger(usage, "cache_read_input_tokens");
            outputTokens = ReadInteger(usage, "output_tokens");
        }
        return string.IsNullOrWhiteSpace(content)
            ? null
            : new("claude-cli", settings.Model, content.Trim(), inputTokens, outputTokens);
    }

    private async Task<LlmCompletion?> CompleteCodexAsync(
        LlmRuntimeSettings settings,
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "exec",
            "--ephemeral",
            "--strict-config",
            "--sandbox", "read-only",
            "--ignore-user-config",
            "--ignore-rules",
            "--skip-git-repo-check",
            "--config", "approval_policy=\"never\"",
            "--config", "web_search=\"disabled\"",
            "--config", "features.shell_tool=false",
            "--config", "features.unified_exec=false",
            "--config", "features.multi_agent=false",
            "--config", "features.apps=false",
            "--config", "features.hooks=false",
            "--config", "features.remote_plugin=false",
            "--config", "project_doc_max_bytes=0",
            "--color", "never",
            "--json",
            "--model", settings.Model,
            "-",
        };
        string prompt = $"""
            <ephemeris-system>
            {systemPrompt}
            Command, web-search, app, hook, and multi-agent tools are disabled for
            this run. Do not inspect the filesystem, invoke commands, browse, or
            call tools. All context needed for this request is supplied below.
            Return only the requested Markdown.
            </ephemeris-system>

            <ephemeris-request>
            {userPrompt}
            </ephemeris-request>
            """;
        LlmCommandResult result = await commandRunner.RunAsync(
            CodexExecutable, arguments, prompt, CompletionTimeout, cancellationToken);
        if (result.TimedOut || result.ExitCode != 0)
        {
            logger.LogWarning("Codex CLI failed with exit {ExitCode}: {Error}",
                result.ExitCode, BoundedError(result.StandardError));
            return null;
        }

        string content = string.Empty;
        int inputTokens = 0;
        int outputTokens = 0;
        foreach (string line in result.StandardOutput.Split('\n',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(line,
                    new JsonDocumentOptions { MaxDepth = 64 });
                JsonElement root = document.RootElement;
                string type = root.TryGetProperty("type", out JsonElement typeElement)
                    ? typeElement.GetString() ?? string.Empty : string.Empty;
                if (type == "item.completed"
                    && root.TryGetProperty("item", out JsonElement item)
                    && item.TryGetProperty("type", out JsonElement itemType)
                    && itemType.GetString() == "agent_message"
                    && item.TryGetProperty("text", out JsonElement text))
                    content = text.GetString() ?? content;
                if (type == "turn.completed"
                    && root.TryGetProperty("usage", out JsonElement usage))
                {
                    inputTokens = ReadInteger(usage, "input_tokens");
                    outputTokens = ReadInteger(usage, "output_tokens");
                }
            }
            catch (JsonException)
            {
                // Ignore non-event diagnostic lines; a final agent message is required below.
            }
        }
        return string.IsNullOrWhiteSpace(content)
            ? null
            : new("codex-cli", settings.Model, content.Trim(), inputTokens, outputTokens);
    }

    private async Task<LlmProviderHealth> CheckHttpModelsAsync(
        LlmRuntimeSettings settings,
        bool includeApiKey,
        CancellationToken cancellationToken)
    {
        using HttpClient client = httpClientFactory.CreateClient(nameof(LlmProviderRouter));
        client.Timeout = TimeSpan.FromSeconds(8);
        if (includeApiKey)
        {
            string? apiKey = configuration["Llm:ApiKey"]
                ?? Environment.GetEnvironmentVariable("EPHEMERIS_LLM_API_KEY");
            if (!string.IsNullOrWhiteSpace(apiKey))
                client.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }
        using HttpResponseMessage response = await client.GetAsync(
            NormalizeModelsEndpoint(settings.Endpoint), cancellationToken);
        if (!response.IsSuccessStatusCode)
            return new(false, $"Provider returned HTTP {(int)response.StatusCode}.");
        string json = await ReadBoundedAsync(response.Content, 2 * 1024 * 1024, cancellationToken);
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        bool found = document.RootElement.TryGetProperty("data", out JsonElement data)
            && data.ValueKind == JsonValueKind.Array
            && data.EnumerateArray().Any(item =>
                item.TryGetProperty("id", out JsonElement id)
                && string.Equals(id.GetString(), settings.Model, StringComparison.Ordinal));
        return found
            ? new(true, $"Connected to {ProviderLabel(settings.Provider)}; model {settings.Model} is available.")
            : new(false, $"Connected, but model {settings.Model} is not installed or available.");
    }

    private async Task<LlmProviderHealth> CheckCommandAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string successMessage,
        CancellationToken cancellationToken)
    {
        LlmCommandResult result = await commandRunner.RunAsync(
            executable, arguments, string.Empty, TimeSpan.FromSeconds(15), cancellationToken);
        if (result.TimedOut) return new(false, $"{Path.GetFileName(executable)} status check timed out.");
        if (result.ExitCode == 0) return new(true, successMessage);
        string error = BoundedError(result.StandardError);
        if (string.IsNullOrWhiteSpace(error)) error = BoundedError(result.StandardOutput);
        return new(false, string.IsNullOrWhiteSpace(error)
            ? $"{Path.GetFileName(executable)} is not authenticated."
            : error);
    }

    private static string ProviderLabel(string provider) => provider switch
    {
        "ollama" => "Ollama",
        "claude" => "Claude",
        "codex" => "Codex",
        "openai-compatible" => "the configured endpoint",
        _ => "the provider",
    };

    private static string NormalizeCompletionEndpoint(string value)
    {
        string endpoint = value.TrimEnd('/');
        if (endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return endpoint;
        if (endpoint.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            return endpoint + "/chat/completions";
        return endpoint + "/v1/chat/completions";
    }

    private static string NormalizeModelsEndpoint(string value)
    {
        string endpoint = value.TrimEnd('/');
        const string completions = "/chat/completions";
        if (endpoint.EndsWith(completions, StringComparison.OrdinalIgnoreCase))
            endpoint = endpoint[..^completions.Length];
        if (endpoint.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            return endpoint + "/models";
        return endpoint + "/v1/models";
    }

    private static int ReadInteger(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement value)
            || !value.TryGetInt64(out long number)) return 0;
        return (int)Math.Clamp(number, 0, int.MaxValue);
    }

    private static string BoundedError(string value)
    {
        string trimmed = value.Trim();
        return trimmed.Length <= 2_000 ? trimmed : trimmed[..2_000] + "…";
    }

    private static async Task<string> ReadBoundedAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[8_192];
        while (output.Length < maximumBytes)
        {
            int read = await stream.ReadAsync(
                buffer.AsMemory(0, Math.Min(buffer.Length, maximumBytes - (int)output.Length)),
                cancellationToken);
            if (read == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
