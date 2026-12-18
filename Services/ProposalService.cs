using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ephemeris.Indexing;
using Ephemeris.Models;

namespace Ephemeris.Services;

public sealed record ProposalReviewResult(
    bool Success,
    string Message,
    ProposalRecord? Proposal);

public sealed partial class ProposalService(
    EphemerisStore store,
    IConfiguration configuration,
    IndexingWorker indexingWorker,
    ILogger<ProposalService> logger)
{
    private const string PlanStart = "<!-- ephemeris:plan:start -->";
    private const string PlanEnd = "<!-- ephemeris:plan:end -->";

    [GeneratedRegex("^(?<indent>\\s*)[-*+]\\s+\\[(?<state>[ xX])\\]\\s+(?<title>.+?)\\s*$")]
    private static partial Regex TaskLinePattern();

    [GeneratedRegex("^#{1,2}\\s+(?<heading>.+?)\\s*$")]
    private static partial Regex SectionHeadingPattern();

    [GeneratedRegex("\\[(?:E|W)\\d+\\]")]
    private static partial Regex EvidenceCitationPattern();

    [GeneratedRegex("[^\\p{L}\\p{N}]+")]
    private static partial Regex NonTitleCharacterPattern();

    public async Task<ProposalRecord> CreateManagedPlanAsync(
        ProjectRecord project,
        ProposalKind kind,
        string markdown,
        string agentRunId,
        string createdBy,
        CancellationToken cancellationToken)
    {
        string target = ResolveTarget(project);
        EnsureAllowed(target);
        string before = File.Exists(target)
            ? await File.ReadAllTextAsync(target, cancellationToken)
            : BuildNewDocument(project);
        string managed = $"{PlanStart}\n{markdown.Trim()}\n{PlanEnd}";
        string after = ReplaceManagedBlock(before, managed);
        var proposal = new ProposalRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            ProjectId = project.Id,
            Kind = kind,
            Status = ProposalStatus.Pending,
            Title = kind == ProposalKind.Reconcile
                ? $"Reconcile {project.Name} plan"
                : $"Plan {project.Name}",
            Summary = FirstMeaningfulLine(markdown),
            TargetPath = target,
            BaseHash = Hash(before),
            BeforeContent = before,
            AfterContent = after,
            Diff = LineDiff.Create(before, after),
            AgentRunId = agentRunId,
            CreatedBy = createdBy,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await store.InsertProposalAsync(proposal, cancellationToken);
        return proposal;
    }

    public async Task<ProposalRecord?> CreateFeatureAdditionAsync(
        ProjectRecord project,
        string markdown,
        IReadOnlyCollection<string> trackedWorkTitles,
        string agentRunId,
        string createdBy,
        CancellationToken cancellationToken)
    {
        string target = ResolveTarget(project);
        EnsureAllowed(target);
        string before = File.Exists(target)
            ? await File.ReadAllTextAsync(target, cancellationToken)
            : BuildNewDocument(project);
        string? after = BuildFeatureAddition(before, markdown, trackedWorkTitles);
        if (after is null) return null;

        var proposal = new ProposalRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            ProjectId = project.Id,
            Kind = ProposalKind.Plan,
            Status = ProposalStatus.Pending,
            Title = $"Add feature candidates to {project.Name} plan",
            Summary = FirstMeaningfulLine(markdown),
            TargetPath = target,
            BaseHash = Hash(before),
            BeforeContent = before,
            AfterContent = after,
            Diff = LineDiff.Create(before, after),
            AgentRunId = agentRunId,
            CreatedBy = createdBy,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await store.InsertProposalAsync(proposal, cancellationToken);
        return proposal;
    }

    internal static string? BuildFeatureAddition(
        string before,
        string markdown,
        IEnumerable<string>? trackedWorkTitles = null)
    {
        var trackedTitles = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in before.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            Match tracked = TaskLinePattern().Match(line);
            if (!tracked.Success) continue;
            string key = NormalizeTaskTitle(tracked.Groups["title"].Value);
            if (key.Length > 0) trackedTitles.Add(key);
        }
        foreach (string title in trackedWorkTitles ?? [])
        {
            string key = NormalizeTaskTitle(title);
            if (key.Length > 0) trackedTitles.Add(key);
        }

        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var candidates = new List<string>();
        bool candidateSection = false;
        for (int index = 0; index < lines.Length && candidates.Count < 5; index++)
        {
            Match heading = SectionHeadingPattern().Match(lines[index]);
            if (heading.Success)
            {
                string value = heading.Groups["heading"].Value.Trim();
                candidateSection = value.StartsWith("tasks", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("feature candidate", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("candidate feature", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!candidateSection) continue;

            Match task = TaskLinePattern().Match(lines[index]);
            if (!task.Success || task.Groups["state"].Value != " ") continue;
            int baseIndent = task.Groups["indent"].Value.Length;
            if (baseIndent > 3) continue;

            string title = task.Groups["title"].Value.Trim();
            var block = new List<string> { $"- [ ] {title}" };
            int next = index + 1;
            for (; next < lines.Length; next++)
            {
                string detail = lines[next];
                if (SectionHeadingPattern().IsMatch(detail) || TaskLinePattern().IsMatch(detail))
                    break;
                if (string.IsNullOrWhiteSpace(detail))
                {
                    block.Add(string.Empty);
                    continue;
                }
                int detailIndent = detail.Length - detail.TrimStart().Length;
                if (detailIndent <= baseIndent) break;
                block.Add(detail);
            }
            index = next - 1;

            string key = NormalizeTaskTitle(title);
            string candidate = string.Join('\n', block).TrimEnd();
            if (key.Length == 0 || trackedTitles.Contains(key)
                || !EvidenceCitationPattern().IsMatch(candidate))
                continue;
            trackedTitles.Add(key);
            candidates.Add(candidate);
        }

        if (candidates.Count == 0) return null;
        string addition = "## Tasks — Feature candidates\n\n"
            + string.Join("\n\n", candidates);

        int start = before.IndexOf(PlanStart, StringComparison.Ordinal);
        if (start >= 0)
        {
            int end = before.IndexOf(PlanEnd, start + PlanStart.Length, StringComparison.Ordinal);
            if (end < 0) return null;
            string prefix = before[..end];
            string separator = prefix.EndsWith("\n\n", StringComparison.Ordinal)
                ? string.Empty
                : prefix.EndsWith('\n') ? "\n" : "\n\n";
            return prefix + separator + addition + "\n" + before[end..];
        }

        string managed = $"{PlanStart}\n{addition}\n{PlanEnd}";
        return ReplaceManagedBlock(before, managed);
    }

    private static string NormalizeTaskTitle(string value)
    {
        string withoutCitations = EvidenceCitationPattern().Replace(value, string.Empty);
        return NonTitleCharacterPattern().Replace(
            withoutCitations.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), " ").Trim();
    }

    public async Task<ProposalRecord> CreatePulseLogAsync(
        ProjectRecord project,
        PulseSessionRecord session,
        IReadOnlyList<PulseEntryRecord> entries,
        string? agentRunId,
        string createdBy,
        CancellationToken cancellationToken)
    {
        string target = ResolvePulseLogTarget(project);
        EnsureAllowed(target);
        string before = File.Exists(target)
            ? await File.ReadAllTextAsync(target, cancellationToken)
            : BuildNewPulseLog(project);
        string entry = BuildPulseLogEntry(session, entries);
        string separator = before.EndsWith('\n') ? "\n" : "\n\n";
        string after = before + separator + entry.Trim() + "\n";
        var proposal = new ProposalRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            ProjectId = project.Id,
            Kind = ProposalKind.PulseLog,
            Status = ProposalStatus.Pending,
            Title = $"Log Pulse: {session.Title}",
            Summary = session.ClosingSummary,
            TargetPath = target,
            BaseHash = Hash(before),
            BeforeContent = before,
            AfterContent = after,
            Diff = LineDiff.Create(before, after),
            AgentRunId = agentRunId,
            CreatedBy = createdBy,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await store.InsertProposalAsync(proposal, cancellationToken);
        return proposal;
    }

    public async Task<ProposalReviewResult> AcceptAsync(
        string proposalId,
        string actor,
        CancellationToken cancellationToken)
    {
        ProposalRecord? proposal = await store.GetProposalAsync(proposalId, cancellationToken);
        if (proposal is null) return new(false, "Proposal not found.", null);
        if (proposal.Status != ProposalStatus.Pending)
            return new(false, $"Proposal is already {proposal.Status.ToString().ToLowerInvariant()}.", proposal);
        if (!configuration.GetValue("WriteBack:Enabled", true))
            return new(false, "Markdown write-back is disabled.", proposal);

        try
        {
            EnsureAllowed(proposal.TargetPath);
            string current = File.Exists(proposal.TargetPath)
                ? await File.ReadAllTextAsync(proposal.TargetPath, cancellationToken)
                : BuildMissingBaseline(proposal);
            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(Hash(current)),
                    Convert.FromHexString(proposal.BaseHash)))
            {
                ProposalRecord? stale = await store.ReviewProposalAsync(
                    proposalId, ProposalStatus.Stale, actor,
                    "The target changed after this proposal was generated.", cancellationToken);
                return new(false, "The Markdown file changed; regenerate the proposal before accepting it.", stale);
            }

            string? directory = Path.GetDirectoryName(proposal.TargetPath);
            if (string.IsNullOrWhiteSpace(directory))
                return new(false, "Proposal target has no parent directory.", proposal);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory,
                $".{Path.GetFileName(proposal.TargetPath)}.ephemeris-{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllTextAsync(temporary, proposal.AfterContent, new UTF8Encoding(false), cancellationToken);
                File.Move(temporary, proposal.TargetPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            ProposalRecord? accepted = await store.ReviewProposalAsync(
                proposalId, ProposalStatus.Accepted, actor,
                "Accepted and written atomically.", cancellationToken);
            indexingWorker.Request("proposal-accepted");
            return new(true, "Proposal accepted and written to Markdown.", accepted);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logger.LogWarning(exception, "Proposal {ProposalId} could not be accepted", proposalId);
            ProposalRecord? failed = await store.ReviewProposalAsync(
                proposalId, ProposalStatus.Failed, actor, exception.Message, cancellationToken);
            return new(false, exception.Message, failed);
        }
    }

    public async Task<ProposalReviewResult> RejectAsync(
        string proposalId,
        string actor,
        string? message,
        CancellationToken cancellationToken)
    {
        ProposalRecord? proposal = await store.GetProposalAsync(proposalId, cancellationToken);
        if (proposal is null) return new(false, "Proposal not found.", null);
        if (proposal.Status != ProposalStatus.Pending)
            return new(false, $"Proposal is already {proposal.Status.ToString().ToLowerInvariant()}.", proposal);
        ProposalRecord? rejected = await store.ReviewProposalAsync(
            proposalId, ProposalStatus.Rejected, actor,
            string.IsNullOrWhiteSpace(message) ? "Rejected by reviewer." : message.Trim(), cancellationToken);
        return new(true, "Proposal rejected.", rejected);
    }

    private string ResolveTarget(ProjectRecord project)
    {
        if (!string.IsNullOrWhiteSpace(project.PrimarySourcePath))
            return Path.GetFullPath(project.PrimarySourcePath);
        string root = AllowedRoots().FirstOrDefault()
            ?? throw new InvalidOperationException("No write-back root is configured.");
        return Path.Combine(root, "07 Projects", project.Name, $"{project.Name} - Plan.md");
    }

    private string ResolvePulseLogTarget(ProjectRecord project)
    {
        string fileName = SafeFileName(project.Name) + " - Pulse Log.md";
        if (!string.IsNullOrWhiteSpace(project.PrimarySourcePath))
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(project.PrimarySourcePath));
            if (!string.IsNullOrWhiteSpace(directory)) return Path.Combine(directory, fileName);
        }
        string root = AllowedRoots().FirstOrDefault()
            ?? throw new InvalidOperationException("No write-back root is configured.");
        return Path.Combine(root, "07 Projects", SafeFileName(project.Name), fileName);
    }

    private IReadOnlyList<string> AllowedRoots()
    {
        var roots = configuration.GetSection("WriteBack:AllowedRoots").Get<string[]>()
            ?.Select(EphemerisPaths.ExpandPath)
            .Where(path => path is not null)
            .Cast<string>()
            .ToList() ?? [];
        string? vault = EphemerisPaths.ExpandPath(configuration["Sources:Vault:Root"]);
        if (vault is null)
        {
            string conventional = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Documents", "knowledge-base");
            if (Directory.Exists(conventional)) vault = conventional;
        }
        if (vault is not null) roots.Add(vault);
        return roots.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
    }

    private void EnsureAllowed(string target)
    {
        string full = Path.GetFullPath(target);
        bool allowed = AllowedRoots().Any(root => IsWithin(root, full));
        if (!allowed) throw new InvalidOperationException("Proposal target is outside every allowed write-back root.");

        // Refuse symlinked existing path components. This keeps a path that
        // lexically lives in the vault from escaping it during write-back.
        string? current = File.Exists(full) ? full : Path.GetDirectoryName(full);
        while (!string.IsNullOrWhiteSpace(current))
        {
            FileSystemInfo info = Directory.Exists(current)
                ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.Exists && info.LinkTarget is not null)
                throw new InvalidOperationException("Proposal target traverses a symbolic link.");
            if (AllowedRoots().Any(root => string.Equals(root, current, StringComparison.Ordinal))) break;
            current = Path.GetDirectoryName(current);
        }
    }

    private static bool IsWithin(string root, string target)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(target));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Path.IsPathRooted(relative);
    }

    private static string BuildNewDocument(ProjectRecord project) => $"""
        ---
        summary: Ephemeris-managed execution plan for {project.Name}.
        status: active
        tags: [projects, ephemeris]
        ---

        # {project.Name} - Plan

        """;

    private static string BuildNewPulseLog(ProjectRecord project) => $"""
        ---
        summary: Evidence-backed Pulse execution log for {project.Name}.
        status: active
        tags: [projects, ephemeris, pulse]
        ---

        # {project.Name} - Pulse Log
        """;

    private static string BuildPulseLogEntry(
        PulseSessionRecord session,
        IReadOnlyList<PulseEntryRecord> entries)
    {
        DateTimeOffset finished = session.CompletedAt ?? DateTimeOffset.UtcNow;
        int minutes = Math.Max(1, (int)Math.Round(
            (finished - session.StartedAt).TotalMinutes - session.PausedSeconds / 60d));
        var output = new StringBuilder();
        output.AppendLine($"## {finished.ToLocalTime():yyyy-MM-dd HH:mm} — {session.Title}");
        output.AppendLine();
        output.AppendLine($"- **Outcome:** {session.Outcome?.ToString() ?? "Unknown"}");
        output.AppendLine($"- **Focus:** {minutes} minutes ({session.Energy} energy, {session.Mode} mode)");
        output.AppendLine($"- **Objective:** {session.Objective}");
        output.AppendLine($"- **Summary:** {session.ClosingSummary}");
        output.AppendLine($"- **Session:** `ephemeris://pulse/sessions/{session.Id}`");
        if (!string.IsNullOrWhiteSpace(session.WorkItemId))
            output.AppendLine($"- **Work item:** `ephemeris://work-items/{session.WorkItemId}`");

        PulseEntryRecord[] meaningful = entries
            .Where(entry => entry.Kind != PulseEntryKind.System)
            .OrderBy(entry => entry.CreatedAt)
            .ToArray();
        if (meaningful.Length > 0)
        {
            output.AppendLine();
            output.AppendLine("### Flight recorder");
            output.AppendLine();
            foreach (PulseEntryRecord item in meaningful)
            {
                string evidence = string.IsNullOrWhiteSpace(item.EvidenceUri)
                    ? string.Empty : $" ([evidence]({item.EvidenceUri}))";
                output.AppendLine($"- **{item.Kind} · {item.CreatedAt.ToLocalTime():HH:mm}:** {item.Content}{evidence}");
            }
        }
        return output.ToString();
    }

    private static string BuildMissingBaseline(ProposalRecord proposal) =>
        proposal.BeforeContent;

    internal static string ReplaceManagedBlock(string content, string block)
    {
        int start = content.IndexOf(PlanStart, StringComparison.Ordinal);
        int end = content.IndexOf(PlanEnd, StringComparison.Ordinal);
        if (start >= 0 && end >= start)
        {
            end += PlanEnd.Length;
            return content[..start] + block + content[end..];
        }
        string separator = content.EndsWith('\n') ? "\n" : "\n\n";
        return content + separator + "## Ephemeris Plan\n\n" + block + "\n";
    }

    internal static string Hash(string content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

    private static string FirstMeaningfulLine(string markdown) =>
        markdown.Split('\n').Select(line => line.Trim().TrimStart('#').Trim())
            .FirstOrDefault(line => line.Length > 0) is { } value
            ? (value.Length <= 300 ? value : value[..300] + "…")
            : "Generated project plan";

    private static string SafeFileName(string value)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string cleaned = new(value.Select(character =>
            character is '/' or '\\' || invalid.Contains(character) ? '-' : character).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "Project" : cleaned.Trim();
    }
}

public static class LineDiff
{
    public static string Create(string before, string after)
    {
        string[] left = before.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string[] right = after.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if ((long)left.Length * right.Length > 2_000_000)
            return $"--- before\n+++ after\n@@ content replaced: {left.Length} → {right.Length} lines @@";

        var lengths = new int[left.Length + 1, right.Length + 1];
        for (int i = left.Length - 1; i >= 0; i--)
            for (int j = right.Length - 1; j >= 0; j--)
                lengths[i, j] = string.Equals(left[i], right[j], StringComparison.Ordinal)
                    ? lengths[i + 1, j + 1] + 1
                    : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);

        var output = new StringBuilder("--- before\n+++ after\n");
        int x = 0;
        int y = 0;
        while (x < left.Length && y < right.Length)
        {
            if (string.Equals(left[x], right[y], StringComparison.Ordinal))
            {
                output.Append(' ').AppendLine(left[x]);
                x++;
                y++;
            }
            else if (lengths[x + 1, y] >= lengths[x, y + 1])
            {
                output.Append('-').AppendLine(left[x++]);
            }
            else
            {
                output.Append('+').AppendLine(right[y++]);
            }
        }
        while (x < left.Length) output.Append('-').AppendLine(left[x++]);
        while (y < right.Length) output.Append('+').AppendLine(right[y++]);
        return output.ToString();
    }
}
