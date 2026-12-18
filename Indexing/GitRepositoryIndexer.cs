using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Ephemeris.Models;
using Ephemeris.Services;

namespace Ephemeris.Indexing;

public sealed class GitRepositoryIndexer(
    EphemerisStore store,
    IConfiguration configuration,
    ILogger<GitRepositoryIndexer> logger)
{
    public async Task<IndexingStats> IndexAsync(CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        IReadOnlyList<ProjectRecord> projects = await store.ListProjectsAsync(includeArchived: true, cancellationToken);
        IReadOnlyList<GitRepositorySource> sources = ReadConfiguredSources()
            .Concat(projects
                .Where(project => !string.IsNullOrWhiteSpace(project.RepositoryPath))
                .Select(project => new GitRepositorySource(
                    project.Name,
                    project.RepositoryPath!,
                    project.Slug,
                    project.RepositoryUrl,
                    [])))
            .GroupBy(source => Path.GetFullPath(source.Path), StringComparer.Ordinal)
            .Select(group => group.First())
            .Take(Math.Clamp(configuration.GetValue("Sources:Git:MaximumRepositories", 64), 1, 256))
            .ToArray();

        int repositories = 0;
        int changed = 0;
        foreach (GitRepositorySource source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path;
            try { path = Path.GetFullPath(EphemerisPaths.ExpandPath(source.Path) ?? source.Path); }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
            {
                warnings.Add($"Invalid repository path for {source.Name}: {exception.Message}");
                continue;
            }
            if (!Directory.Exists(path) || !Directory.Exists(Path.Combine(path, ".git")))
            {
                warnings.Add($"Git repository unavailable: {path}");
                continue;
            }

            try
            {
                ProjectRecord project = await ResolveProjectAsync(source, path, projects, cancellationToken);
                GitSnapshot snapshot = await ReadSnapshotAsync(path, cancellationToken);
                await store.UpdateProjectRepositoryAsync(
                    project.Id,
                    path,
                    snapshot.RemoteUrl ?? source.RepositoryUrl,
                    snapshot.Branch,
                    snapshot.Commits.FirstOrDefault()?.Timestamp,
                    cancellationToken);

                if (await PutEvidenceAsync(project.Id, EvidenceKind.Branch, path, "head",
                        $"{project.Name}: {snapshot.Branch}",
                        snapshot.HeadSummary, snapshot.HeadHash,
                        snapshot.Timestamp, new { snapshot.Branch, snapshot.HeadHash, snapshot.RemoteUrl },
                        cancellationToken)) changed++;

                string statusHash = MarkdownKnowledgeParser.Hash(snapshot.WorkingTree);
                if (await PutEvidenceAsync(project.Id, EvidenceKind.WorkingTree, path, "status",
                        snapshot.Dirty ? "Uncommitted repository changes" : "Working tree clean",
                        snapshot.WorkingTree, statusHash,
                        snapshot.Timestamp, new { snapshot.Dirty }, cancellationToken)) changed++;

                foreach (GitCommit commit in snapshot.Commits)
                {
                    if (await PutEvidenceAsync(project.Id, EvidenceKind.Commit, path, commit.Hash,
                            commit.Subject, $"{commit.ShortHash} · {commit.Author} · {commit.Subject}",
                            commit.Hash, commit.Timestamp,
                            new { commit.Hash, commit.ShortHash, commit.Author, commit.Subject },
                            cancellationToken)) changed++;
                }

                changed += await IndexTestResultsAsync(project.Id, path, source.TestResultPaths, cancellationToken);
                repositories++;
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException)
            {
                warnings.Add($"Git index failed for {source.Name}: {exception.Message}");
            }
        }

        logger.LogInformation("Git index complete: {Repositories} repositories, {Changed} changed evidence",
            repositories, changed);
        return new IndexingStats(0, 0, repositories, changed, warnings);
    }

    private IReadOnlyList<GitRepositorySource> ReadConfiguredSources()
    {
        var result = new List<GitRepositorySource>();
        foreach (IConfigurationSection section in configuration.GetSection("Sources:Git:Repositories").GetChildren())
        {
            string? path = section["Path"];
            if (string.IsNullOrWhiteSpace(path)) continue;
            result.Add(new GitRepositorySource(
                section["Name"] ?? Path.GetFileName(path.TrimEnd('/', Path.DirectorySeparatorChar)),
                path,
                section["ProjectSlug"],
                section["RepositoryUrl"],
                section.GetSection("TestResultPaths").Get<string[]>() ?? []));
        }
        return result;
    }

    private async Task<ProjectRecord> ResolveProjectAsync(
        GitRepositorySource source,
        string path,
        IReadOnlyList<ProjectRecord> projects,
        CancellationToken cancellationToken)
    {
        string desiredSlug = source.ProjectSlug ?? EphemerisStore.Slugify(source.Name);
        ProjectRecord? existing = projects.FirstOrDefault(project =>
            string.Equals(project.Slug, desiredSlug, StringComparison.OrdinalIgnoreCase)
            || string.Equals(project.RepositoryPath, path, StringComparison.Ordinal));
        if (existing is not null) return existing;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        return await store.UpsertIndexedProjectAsync(new ProjectRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Slug = desiredSlug,
            Name = source.Name,
            Summary = "Project discovered from a configured Git repository.",
            Status = ProjectStatus.Active,
            Health = ProjectHealth.Unknown,
            RepositoryPath = path,
            RepositoryUrl = source.RepositoryUrl,
            CreatedAt = now,
            UpdatedAt = now,
            LastActivityAt = now,
        }, cancellationToken);
    }

    private async Task<GitSnapshot> ReadSnapshotAsync(string path, CancellationToken cancellationToken)
    {
        string branch = (await RunGitAsync(path, ["branch", "--show-current"], cancellationToken)).Trim();
        if (branch.Length == 0)
            branch = (await RunGitAsync(path, ["rev-parse", "--short", "HEAD"], cancellationToken)).Trim();
        string remote = (await RunGitAsync(path, ["remote", "get-url", "origin"], cancellationToken, allowFailure: true)).Trim();
        string status = (await RunGitAsync(path, ["status", "--short", "--branch"], cancellationToken)).Trim();
        string log = await RunGitAsync(path,
            ["log", "-40", "--date=iso-strict", "--pretty=format:%H%x1f%h%x1f%aI%x1f%an%x1f%s%x1e"],
            cancellationToken);
        GitCommit[] commits = ParseLog(log);
        GitCommit? head = commits.FirstOrDefault();
        return new GitSnapshot(
            branch,
            remote.Length == 0 ? null : remote,
            head?.Hash ?? string.Empty,
            head?.Subject ?? "Repository has no commits",
            status,
            status.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Any(line => !line.StartsWith("##", StringComparison.Ordinal)),
            commits,
            head?.Timestamp ?? DateTimeOffset.UtcNow);
    }

    internal static GitCommit[] ParseLog(string output)
    {
        return output.Split('\x1e', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => record.Trim('\r', '\n'))
            .Select(record => record.Split('\x1f'))
            .Where(parts => parts.Length >= 5 && DateTimeOffset.TryParse(parts[2], out _))
            .Select(parts => new GitCommit(
                parts[0], parts[1], DateTimeOffset.Parse(parts[2]), parts[3],
                string.Join(" ", parts.Skip(4)).Trim()))
            .ToArray();
    }

    private async Task<string> RunGitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool allowFailure = false)
    {
        string executable = configuration["Sources:Git:Executable"] ?? "git";
        var start = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("color.ui=false");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("core.quotepath=false");
        foreach (string argument in arguments) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Could not start git.");
        Task<string> stdout = ReadBoundedAsync(process.StandardOutput, 2 * 1024 * 1024, cancellationToken);
        Task<string> stderr = ReadBoundedAsync(process.StandardError, 128 * 1024, cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        string output = await stdout;
        string error = await stderr;
        if (process.ExitCode != 0 && !allowFailure)
            throw new InvalidOperationException($"git {arguments[0]} failed: {error.Trim()}");
        return process.ExitCode == 0 ? output : string.Empty;
    }

    private async Task<int> IndexTestResultsAsync(
        string projectId,
        string repository,
        IReadOnlyList<string> configuredPaths,
        CancellationToken cancellationToken)
    {
        IEnumerable<string> files = configuredPaths.Count == 0
            ? Directory.EnumerateFiles(repository, "*.trx", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .OrderByDescending(File.GetLastWriteTimeUtc).Take(5)
            : configuredPaths.SelectMany(pattern => ResolveResultFiles(repository, pattern));
        int changed = 0;
        foreach (string file in files.Distinct(StringComparer.Ordinal).Take(25))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || info.Length > 8 * 1024 * 1024) continue;
                string content = await File.ReadAllTextAsync(file, cancellationToken);
                TestResultSummary summary = ParseTestResult(content, file);
                if (await PutEvidenceAsync(projectId, EvidenceKind.TestResult, repository,
                        Path.GetRelativePath(repository, file), summary.Title, summary.Summary,
                        MarkdownKnowledgeParser.Hash(content), info.LastWriteTimeUtc,
                        summary, cancellationToken)) changed++;
            }
            catch (Exception exception) when (exception is IOException or System.Xml.XmlException)
            {
                logger.LogDebug(exception, "Skipped unreadable test result {TestResult}", file);
            }
        }
        return changed;
    }

    internal static TestResultSummary ParseTestResult(string xml, string path)
    {
        XDocument document = XDocument.Parse(xml);
        XElement? counters = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Counters");
        if (counters is not null)
        {
            int total = AttributeInt(counters, "total");
            int passed = AttributeInt(counters, "passed");
            int failed = AttributeInt(counters, "failed");
            return new TestResultSummary(
                failed == 0 ? "Test run passed" : "Test run has failures",
                $"{passed}/{total} passed; {failed} failed",
                total, passed, failed);
        }
        XElement? suite = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "testsuite")
            ?? document.Root;
        int tests = AttributeInt(suite, "tests");
        int failures = AttributeInt(suite, "failures") + AttributeInt(suite, "errors");
        int successful = Math.Max(0, tests - failures);
        return new TestResultSummary(
            failures == 0 ? "Test run passed" : "Test run has failures",
            $"{successful}/{tests} passed; {failures} failed",
            tests, successful, failures);
    }

    private async Task<bool> PutEvidenceAsync<T>(
        string projectId,
        EvidenceKind kind,
        string repository,
        string sourceRef,
        string title,
        string summary,
        string contentHash,
        DateTimeOffset observedAt,
        T metadata,
        CancellationToken cancellationToken)
    {
        string sourceUri = "git+file://" + repository.Replace(" ", "%20", StringComparison.Ordinal);
        string id = MarkdownKnowledgeParser.Hash($"evidence|{projectId}|{kind}|{sourceUri}|{sourceRef}")[..32];
        return await store.UpsertEvidenceAsync(new EvidenceRecord
        {
            Id = id,
            ProjectId = projectId,
            Kind = kind,
            Title = title,
            Summary = summary.Length <= 4_000 ? summary : summary[..4_000] + "…",
            SourceUri = sourceUri,
            SourceRef = sourceRef,
            ContentHash = contentHash,
            MetadataJson = JsonSerializer.Serialize(metadata),
            ObservedAt = observedAt,
            IndexedAt = DateTimeOffset.UtcNow,
        }, cancellationToken: cancellationToken);
    }

    private static IEnumerable<string> ResolveResultFiles(string repository, string pattern)
    {
        string expanded = EphemerisPaths.ExpandPath(pattern) ?? pattern;
        if (Path.IsPathFullyQualified(expanded))
            return File.Exists(expanded) ? [expanded] : [];
        string filePattern = Path.GetFileName(pattern);
        return Directory.EnumerateFiles(repository, filePattern, SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
    }

    private static int AttributeInt(XElement? element, string name) =>
        int.TryParse(element?.Attribute(name)?.Value, out int value) ? value : 0;

    private static async Task<string> ReadBoundedAsync(
        StreamReader reader,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var buffer = new char[4_096];
        while (output.Length < maximumBytes)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, maximumBytes - output.Length)), cancellationToken);
            if (read == 0) break;
            output.Append(buffer, 0, read);
        }
        return output.ToString();
    }
}

public sealed record GitCommit(
    string Hash,
    string ShortHash,
    DateTimeOffset Timestamp,
    string Author,
    string Subject);

public sealed record TestResultSummary(
    string Title,
    string Summary,
    int Total,
    int Passed,
    int Failed);

internal sealed record GitSnapshot(
    string Branch,
    string? RemoteUrl,
    string HeadHash,
    string HeadSummary,
    string WorkingTree,
    bool Dirty,
    IReadOnlyList<GitCommit> Commits,
    DateTimeOffset Timestamp);
