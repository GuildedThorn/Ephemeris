using System.Text.Json;
using Ephemeris.Models;
using Ephemeris.Services;

namespace Ephemeris.Indexing;

public sealed class VaultIndexer(
    EphemerisStore store,
    IConfiguration configuration,
    ILogger<VaultIndexer> logger)
{
    public async Task<IndexingStats> IndexAsync(CancellationToken cancellationToken)
    {
        string? root = ResolveVaultRoot();
        if (root is null || !Directory.Exists(root))
            return new IndexingStats(0, 0, 0, 0,
                ["Vault root is not configured or does not exist."]);

        int maximumDocuments = Math.Clamp(
            configuration.GetValue("Sources:Vault:MaximumDocuments", 5_000), 1, 50_000);
        int maximumBytes = Math.Clamp(
            configuration.GetValue("Sources:Vault:MaximumDocumentBytes", 1_048_576), 4_096, 8_388_608);
        string projectsFolder = configuration["Sources:Vault:ProjectsFolder"] ?? "07 Projects";
        string improvementsFolder = configuration["Sources:Vault:ImprovementsFolder"] ?? "08 Improvements";

        var warnings = new List<string>();
        var documents = new List<ParsedMarkdownDocument>();
        foreach (string relativeFolder in new[] { projectsFolder, improvementsFolder })
        {
            string folder = Path.GetFullPath(Path.Combine(root, relativeFolder));
            if (!IsWithin(root, folder) || !Directory.Exists(folder))
            {
                warnings.Add($"Vault folder unavailable: {relativeFolder}");
                continue;
            }

            foreach (string path in Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories)
                         .Order(StringComparer.Ordinal)
                         .Take(Math.Max(0, maximumDocuments - documents.Count)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = new FileInfo(path);
                if (info.Length > maximumBytes)
                {
                    warnings.Add($"Skipped oversized note: {Path.GetRelativePath(root, path)}");
                    continue;
                }
                try
                {
                    string content = await File.ReadAllTextAsync(path, cancellationToken);
                    documents.Add(MarkdownKnowledgeParser.Parse(
                        path,
                        content,
                        Path.GetRelativePath(root, path),
                        info.LastWriteTimeUtc));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Couldn't read {Path.GetRelativePath(root, path)}: {exception.Message}");
                }
            }
        }

        string projectPrefix = projectsFolder.TrimEnd('/', Path.DirectorySeparatorChar)
            .Replace(Path.DirectorySeparatorChar, '/');
        ParsedMarkdownDocument[] projectDocuments = documents
            .Where(document => document.RelativePath.StartsWith(projectPrefix + "/", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var groups = projectDocuments.GroupBy(document => ProjectGroupKey(document, projectPrefix),
            StringComparer.OrdinalIgnoreCase);

        int projectsSeen = 0;
        int evidenceChanged = 0;
        foreach (IGrouping<string, ParsedMarkdownDocument> group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ParsedMarkdownDocument primary = group
                .OrderByDescending(document => document.Title.Contains("Overview", StringComparison.OrdinalIgnoreCase))
                .ThenBy(document => document.RelativePath.Length)
                .First();
            string name = CleanProjectName(primary.Title, group.Key);
            string slug = EphemerisStore.Slugify(name);
            string? repositoryUrl = group.SelectMany(document => document.WebLinks)
                .FirstOrDefault(link => link.Contains("github.com/", StringComparison.OrdinalIgnoreCase));
            DateTimeOffset activity = group.Max(document => document.ModifiedAt);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            ProjectRecord project = await store.UpsertIndexedProjectAsync(new ProjectRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                Slug = slug,
                Name = name,
                Summary = primary.Summary,
                Status = ParseStatus(primary.Status),
                Health = ProjectHealth.Unknown,
                PrimarySourcePath = primary.Path,
                RepositoryUrl = repositoryUrl,
                Tags = group.SelectMany(document => document.Tags)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray(),
                CreatedAt = now,
                UpdatedAt = now,
                LastActivityAt = activity,
            }, cancellationToken);
            projectsSeen++;

            foreach (ParsedMarkdownDocument document in group)
            {
                if (await IndexDocumentAsync(project, document, EvidenceKind.Note, "vault", cancellationToken))
                    evidenceChanged++;
            }
        }

        IReadOnlyList<ProjectRecord> projects = await store.ListProjectsAsync(includeArchived: true, cancellationToken);
        string improvementPrefix = improvementsFolder.TrimEnd('/', Path.DirectorySeparatorChar)
            .Replace(Path.DirectorySeparatorChar, '/');
        foreach (ParsedMarkdownDocument document in documents.Where(document =>
                     document.RelativePath.StartsWith(improvementPrefix + "/", StringComparison.OrdinalIgnoreCase)))
        {
            ProjectRecord? project = MatchImprovement(document, projects);
            if (project is null) continue;
            if (await IndexDocumentAsync(project, document, EvidenceKind.Improvement, "improvement", cancellationToken))
                evidenceChanged++;
        }

        logger.LogInformation(
            "Vault index complete: {Projects} projects, {Documents} documents, {Changed} changed evidence",
            projectsSeen, documents.Count, evidenceChanged);
        return new IndexingStats(projectsSeen, documents.Count, 0, evidenceChanged, warnings);
    }

    private async Task<bool> IndexDocumentAsync(
        ProjectRecord project,
        ParsedMarkdownDocument document,
        EvidenceKind kind,
        string origin,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string id = MarkdownKnowledgeParser.Hash(
            $"evidence|{project.Id}|{kind}|{document.SourceUri}")[..32];
        bool changed = await store.UpsertEvidenceAsync(new EvidenceRecord
        {
            Id = id,
            ProjectId = project.Id,
            Kind = kind,
            Title = document.Title,
            Summary = document.Excerpt,
            SourceUri = document.SourceUri,
            SourceRef = document.RelativePath,
            ContentHash = document.ContentHash,
            MetadataJson = JsonSerializer.Serialize(new
            {
                document.RelativePath,
                document.Tags,
                document.WikiLinks,
                document.WebLinks,
            }),
            ObservedAt = document.ModifiedAt,
            IndexedAt = now,
        }, cancellationToken: cancellationToken);

        WorkItemRecord[] items = document.Items.Select(item => new WorkItemRecord
        {
            Id = MarkdownKnowledgeParser.Hash($"item|{project.Id}|{item.SourceKey}")[..32],
            ProjectId = project.Id,
            Kind = item.Kind,
            Title = item.Title,
            Description = item.Description,
            Status = item.Status,
            Priority = item.Priority,
            Progress = item.Progress,
            DueAt = item.DueAt,
            SourceUri = document.SourceUri,
            SourceLine = item.Line,
            SourceKey = item.SourceKey,
            Origin = origin,
            CreatedAt = document.ModifiedAt,
            UpdatedAt = document.ModifiedAt,
        }).ToArray();
        await store.ReplaceIndexedWorkItemsAsync(
            project.Id, document.SourceUri, origin, items, cancellationToken);
        return changed;
    }

    private string? ResolveVaultRoot()
    {
        string? configured = EphemerisPaths.ExpandPath(configuration["Sources:Vault:Root"]);
        if (configured is not null) return configured;
        string conventional = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Documents", "knowledge-base");
        return Directory.Exists(conventional) ? conventional : null;
    }

    private static string ProjectGroupKey(ParsedMarkdownDocument document, string prefix)
    {
        string remainder = document.RelativePath[(prefix.Length + 1)..];
        int separator = remainder.IndexOf('/');
        return separator < 0 ? Path.GetFileNameWithoutExtension(remainder) : remainder[..separator];
    }

    private static string CleanProjectName(string title, string fallback)
    {
        string value = title
            .Replace(" - Overview", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(" — Overview", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
        return value.Length > 0 ? value : fallback;
    }

    private static ProjectStatus ParseStatus(string status)
    {
        string value = status.Trim().ToLowerInvariant();
        if (value.Contains("complete", StringComparison.Ordinal) || value.Contains("done", StringComparison.Ordinal))
            return ProjectStatus.Complete;
        if (value.Contains("archive", StringComparison.Ordinal)) return ProjectStatus.Archived;
        if (value.Contains("pause", StringComparison.Ordinal) || value.Contains("hold", StringComparison.Ordinal))
            return ProjectStatus.Paused;
        if (value.Contains("block", StringComparison.Ordinal)) return ProjectStatus.Blocked;
        if (value.Contains("idea", StringComparison.Ordinal) || value.Contains("planned", StringComparison.Ordinal))
            return ProjectStatus.Idea;
        return ProjectStatus.Active;
    }

    private static ProjectRecord? MatchImprovement(
        ParsedMarkdownDocument document,
        IReadOnlyList<ProjectRecord> projects)
    {
        return projects
            .Select(project => (project, score: Score(project, document)))
            .Where(value => value.score > 0)
            .OrderByDescending(value => value.score)
            .ThenByDescending(value => value.project.Name.Length)
            .Select(value => value.project)
            .FirstOrDefault();
    }

    private static int Score(ProjectRecord project, ParsedMarkdownDocument document)
    {
        int score = 0;
        string file = Path.GetFileNameWithoutExtension(document.Path);
        if (file.Contains(project.Name, StringComparison.OrdinalIgnoreCase)) score += 10;
        if (EphemerisStore.Slugify(file).Contains(project.Slug, StringComparison.OrdinalIgnoreCase)) score += 8;
        if (document.Title.Contains(project.Name, StringComparison.OrdinalIgnoreCase)) score += 6;
        if (document.WikiLinks.Any(link => link.Contains(project.Name, StringComparison.OrdinalIgnoreCase))) score += 5;
        if (document.Excerpt.Contains(project.Name, StringComparison.OrdinalIgnoreCase)) score += 1;
        return score;
    }

    private static bool IsWithin(string root, string candidate)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(candidate));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Path.IsPathRooted(relative);
    }
}
