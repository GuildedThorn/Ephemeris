using System.Net.Http.Headers;
using System.Text.Json;
using Ephemeris.Models;
using Ephemeris.Services;

namespace Ephemeris.Indexing;

public sealed class GitHubIndexer(
    EphemerisStore store,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<GitHubIndexer> logger)
{
    public async Task<IndexingStats> IndexAsync(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Sources:GitHub:Enabled", false))
            return IndexingStats.Empty;

        var warnings = new List<string>();
        int changed = 0;
        IReadOnlyList<ProjectRecord> projects = await store.ListProjectsAsync(includeArchived: true, cancellationToken);
        using HttpClient client = httpClientFactory.CreateClient(nameof(GitHubIndexer));
        client.BaseAddress = new Uri("https://api.github.com/");
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(
            configuration.GetValue("Sources:GitHub:TimeoutSeconds", 20), 5, 60));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Ephemeris/1.0");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        string? token = configuration["GitHub:Token"]
            ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        if (!string.IsNullOrWhiteSpace(token))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());

        foreach (ProjectRecord project in projects.Where(project => TryParseRepository(project.RepositoryUrl, out _, out _)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            TryParseRepository(project.RepositoryUrl, out string owner, out string repository);
            try
            {
                changed += await IndexIssuesAsync(client, project, owner, repository, cancellationToken);
                changed += await IndexWorkflowRunsAsync(client, project, owner, repository, cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                warnings.Add($"GitHub {owner}/{repository}: {exception.Message}");
            }
            catch (JsonException exception)
            {
                warnings.Add($"GitHub {owner}/{repository} returned invalid data: {exception.Message}");
            }
        }

        logger.LogInformation("GitHub index complete: {Changed} changed evidence", changed);
        return new IndexingStats(0, 0, 0, changed, warnings);
    }

    private async Task<int> IndexIssuesAsync(
        HttpClient client,
        ProjectRecord project,
        string owner,
        string repository,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await client.GetAsync(
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/issues?state=all&sort=updated&direction=desc&per_page=50",
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return 0;
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument document = await JsonDocument.ParseAsync(stream,
            new JsonDocumentOptions { MaxDepth = 32 }, cancellationToken);
        int changed = 0;
        foreach (JsonElement item in document.RootElement.EnumerateArray())
        {
            bool pullRequest = item.TryGetProperty("pull_request", out _);
            string number = item.GetProperty("number").GetInt32().ToString();
            string title = item.GetProperty("title").GetString() ?? $"#{number}";
            string state = item.GetProperty("state").GetString() ?? "unknown";
            string url = item.GetProperty("html_url").GetString() ?? project.RepositoryUrl!;
            string body = item.TryGetProperty("body", out JsonElement bodyElement)
                ? bodyElement.GetString() ?? string.Empty : string.Empty;
            string summary = $"#{number} · {state} · {Truncate(body, 1_500)}".TrimEnd(' ', '·');
            DateTimeOffset observed = item.TryGetProperty("updated_at", out JsonElement updated)
                && DateTimeOffset.TryParse(updated.GetString(), out DateTimeOffset parsed)
                ? parsed : DateTimeOffset.UtcNow;
            string hash = MarkdownKnowledgeParser.Hash($"{state}|{title}|{body}|{observed:O}");
            if (await PutAsync(project.Id,
                    pullRequest ? EvidenceKind.PullRequest : EvidenceKind.Issue,
                    url,
                    number,
                    title,
                    summary,
                    hash,
                    observed,
                    new { number, state, pullRequest, url },
                    cancellationToken)) changed++;
        }
        return changed;
    }

    private async Task<int> IndexWorkflowRunsAsync(
        HttpClient client,
        ProjectRecord project,
        string owner,
        string repository,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await client.GetAsync(
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/actions/runs?per_page=30",
            cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
            return 0;
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument document = await JsonDocument.ParseAsync(stream,
            new JsonDocumentOptions { MaxDepth = 32 }, cancellationToken);
        if (!document.RootElement.TryGetProperty("workflow_runs", out JsonElement runs)) return 0;
        int changed = 0;
        foreach (JsonElement run in runs.EnumerateArray())
        {
            string id = run.GetProperty("id").GetInt64().ToString();
            string name = run.TryGetProperty("name", out JsonElement nameElement)
                ? nameElement.GetString() ?? "CI" : "CI";
            string status = run.TryGetProperty("status", out JsonElement statusElement)
                ? statusElement.GetString() ?? "unknown" : "unknown";
            string conclusion = run.TryGetProperty("conclusion", out JsonElement conclusionElement)
                ? conclusionElement.GetString() ?? status : status;
            string branch = run.TryGetProperty("head_branch", out JsonElement branchElement)
                ? branchElement.GetString() ?? string.Empty : string.Empty;
            string url = run.TryGetProperty("html_url", out JsonElement urlElement)
                ? urlElement.GetString() ?? project.RepositoryUrl! : project.RepositoryUrl!;
            DateTimeOffset observed = run.TryGetProperty("updated_at", out JsonElement updated)
                && DateTimeOffset.TryParse(updated.GetString(), out DateTimeOffset parsed)
                ? parsed : DateTimeOffset.UtcNow;
            string summary = $"{conclusion} · {branch} · run {id}";
            if (await PutAsync(project.Id, EvidenceKind.CiRun, url, id,
                    $"{name}: {conclusion}", summary,
                    MarkdownKnowledgeParser.Hash($"{status}|{conclusion}|{observed:O}"),
                    observed, new { id, name, status, conclusion, branch, url }, cancellationToken)) changed++;
        }
        return changed;
    }

    private async Task<bool> PutAsync<T>(
        string projectId,
        EvidenceKind kind,
        string sourceUri,
        string sourceRef,
        string title,
        string summary,
        string hash,
        DateTimeOffset observed,
        T metadata,
        CancellationToken cancellationToken)
    {
        string id = MarkdownKnowledgeParser.Hash($"github|{projectId}|{kind}|{sourceUri}|{sourceRef}")[..32];
        return await store.UpsertEvidenceAsync(new EvidenceRecord
        {
            Id = id,
            ProjectId = projectId,
            Kind = kind,
            Title = Truncate(title, 500),
            Summary = Truncate(summary, 4_000),
            SourceUri = sourceUri,
            SourceRef = sourceRef,
            ContentHash = hash,
            MetadataJson = JsonSerializer.Serialize(metadata),
            ObservedAt = observed,
            IndexedAt = DateTimeOffset.UtcNow,
        }, cancellationToken: cancellationToken);
    }

    internal static bool TryParseRepository(string? url, out string owner, out string repository)
    {
        owner = string.Empty;
        repository = string.Empty;
        if (string.IsNullOrWhiteSpace(url)) return false;
        string normalized = url.Trim();
        if (normalized.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase))
            normalized = "https://github.com/" + normalized[15..];
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
        string[] parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        owner = parts[0];
        repository = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? parts[1][..^4] : parts[1];
        return owner.Length > 0 && repository.Length > 0;
    }

    private static string Truncate(string value, int maximum) =>
        value.Length <= maximum ? value : value[..maximum].TrimEnd() + "…";
}
