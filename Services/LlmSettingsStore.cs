using System.Text.Json;
using Ephemeris.Models;

namespace Ephemeris.Services;

public sealed record LlmRuntimeSettings(
    string Provider,
    string Model,
    string Endpoint);

public sealed class LlmSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly IConfiguration _configuration;
    private readonly string _settingsPath;
    private readonly object _gate = new();
    private bool _loaded;
    private LlmRuntimeSettings? _saved;

    public LlmSettingsStore(EphemerisPaths paths, IConfiguration configuration)
    {
        _configuration = configuration;
        _settingsPath = Path.Combine(paths.DataDirectory, "llm-provider.json");
    }

    public LlmRuntimeSettings Current
    {
        get
        {
            lock (_gate)
            {
                EnsureLoaded();
                return _saved ?? FromEnvironment();
            }
        }
    }

    public string Source
    {
        get
        {
            lock (_gate)
            {
                EnsureLoaded();
                return _saved is not null
                    ? "saved"
                    : FromEnvironment().Provider == "disabled" ? "default" : "environment";
            }
        }
    }

    public LlmRuntimeSettings Save(UpdateLlmProviderRequest request)
    {
        string provider = request.Provider.Trim().ToLowerInvariant();
        if (provider == "environment")
        {
            lock (_gate)
            {
                if (File.Exists(_settingsPath)) File.Delete(_settingsPath);
                _saved = null;
                _loaded = true;
                return FromEnvironment();
            }
        }

        LlmRuntimeSettings settings = Validate(provider, request.Model, request.Endpoint);
        lock (_gate)
        {
            string temporary = _settingsPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temporary,
                    JsonSerializer.Serialize(settings, JsonOptions) + Environment.NewLine);
                EphemerisPaths.HardenFile(temporary);
                File.Move(temporary, _settingsPath, overwrite: true);
                EphemerisPaths.HardenFile(_settingsPath);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            _saved = settings;
            _loaded = true;
        }
        return settings;
    }

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        if (!File.Exists(_settingsPath)) return;
        try
        {
            LlmRuntimeSettings? value = JsonSerializer.Deserialize<LlmRuntimeSettings>(
                File.ReadAllText(_settingsPath), JsonOptions);
            if (value is not null)
                _saved = Validate(value.Provider, value.Model, value.Endpoint);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            _saved = null;
        }
    }

    private LlmRuntimeSettings FromEnvironment()
    {
        string provider = (_configuration["Llm:Provider"] ?? string.Empty)
            .Trim().ToLowerInvariant();
        string model = _configuration["Llm:Model"] ?? string.Empty;
        string endpoint = _configuration["Llm:Endpoint"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(provider)
            && !string.IsNullOrWhiteSpace(model)
            && !string.IsNullOrWhiteSpace(endpoint))
            provider = "openai-compatible";
        if (string.IsNullOrWhiteSpace(provider)) provider = "disabled";

        try
        {
            return provider switch
            {
                "ollama" => Validate(provider, model, endpoint),
                "claude" => Validate(provider, model, endpoint),
                "codex" => Validate(provider, model, endpoint),
                "openai-compatible" => new(
                    provider,
                    model.Trim(),
                    endpoint.TrimEnd('/')),
                _ => new("disabled", string.Empty, string.Empty),
            };
        }
        catch (ArgumentException)
        {
            return new(provider, model.Trim(), endpoint.TrimEnd('/'));
        }
    }

    private static LlmRuntimeSettings Validate(string provider, string? model, string? endpoint)
    {
        provider = provider.Trim().ToLowerInvariant();
        string selectedModel = model?.Trim() ?? string.Empty;
        string selectedEndpoint = endpoint?.Trim() ?? string.Empty;
        return provider switch
        {
            "disabled" => new(provider, string.Empty, string.Empty),
            "claude" => new(provider,
                string.IsNullOrWhiteSpace(selectedModel) ? "sonnet" : selectedModel,
                string.Empty),
            "codex" => new(provider,
                string.IsNullOrWhiteSpace(selectedModel) ? "gpt-5.6-sol" : selectedModel,
                string.Empty),
            "ollama" => ValidateOllama(selectedModel, selectedEndpoint),
            _ => throw new ArgumentException("Provider must be disabled, ollama, claude, codex, or environment."),
        };
    }

    private static LlmRuntimeSettings ValidateOllama(string model, string endpoint)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new ArgumentException("Choose an Ollama model before saving.");
        if (string.IsNullOrWhiteSpace(endpoint)) endpoint = "http://127.0.0.1:11434";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri)
            || uri.Scheme is not ("http" or "https")
            || !uri.IsLoopback
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("The Ollama endpoint must be an absolute loopback HTTP(S) URL.");
        return new("ollama", model, endpoint.TrimEnd('/'));
    }
}
