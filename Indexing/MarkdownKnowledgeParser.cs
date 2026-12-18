using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ephemeris.Models;

namespace Ephemeris.Indexing;

public sealed record ParsedMarkdownItem(
    WorkItemKind Kind,
    string Title,
    string Description,
    WorkItemStatus Status,
    int Priority,
    int Progress,
    DateTimeOffset? DueAt,
    int Line,
    string SourceKey);

public sealed record ParsedMarkdownDocument(
    string Path,
    string SourceUri,
    string RelativePath,
    string Title,
    string Summary,
    string Status,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> WikiLinks,
    IReadOnlyList<string> WebLinks,
    IReadOnlyList<ParsedMarkdownItem> Items,
    string ContentHash,
    string Excerpt,
    DateTimeOffset ModifiedAt);

public static partial class MarkdownKnowledgeParser
{
    [GeneratedRegex("^#{1,6}\\s+(.+?)\\s*$")]
    private static partial Regex HeadingPattern();

    [GeneratedRegex("^#\\s+(.+?)\\s*$")]
    private static partial Regex TitleHeadingPattern();

    [GeneratedRegex("^\\s*[-*+]\\s+\\[([ xX])\\]\\s+(.+?)\\s*$")]
    private static partial Regex TaskPattern();

    [GeneratedRegex("^\\s*[-*+]\\s+(.+?)\\s*$")]
    private static partial Regex BulletPattern();

    [GeneratedRegex("\\[\\[([^]#|]+)(?:#[^]|]+)?(?:\\|[^]]+)?\\]\\]")]
    private static partial Regex WikiLinkPattern();

    [GeneratedRegex("https?://[^\\s)>]+", RegexOptions.IgnoreCase)]
    private static partial Regex WebLinkPattern();

    [GeneratedRegex("(?:📅|due:?)\\s*(\\d{4}-\\d{2}-\\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex DuePattern();

    [GeneratedRegex("\\s+(?:📅|due:?)\\s*\\d{4}-\\d{2}-\\d{2}", RegexOptions.IgnoreCase)]
    private static partial Regex DueRemovalPattern();

    [GeneratedRegex("\\s+#[a-zA-Z0-9_/-]+")]
    private static partial Regex InlineTagPattern();

    public static ParsedMarkdownDocument Parse(
        string path,
        string content,
        string relativePath,
        DateTimeOffset? modifiedAt = null)
    {
        string normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        string[] lines = normalized.Split('\n');
        Dictionary<string, string> frontmatter = ParseFrontmatter(lines, out int bodyStart);
        string title = FindTitle(lines, bodyStart)
            ?? Path.GetFileNameWithoutExtension(path);
        string summary = frontmatter.GetValueOrDefault("summary")?.Trim(' ', '"', '\'')
            ?? FindSummary(lines, bodyStart);
        IReadOnlyList<string> tags = ParseTags(frontmatter.GetValueOrDefault("tags"));

        var links = WikiLinkPattern().Matches(normalized)
            .Select(match => match.Groups[1].Value.Trim())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var webLinks = WebLinkPattern().Matches(normalized)
            .Select(match => match.Value.TrimEnd('.', ',', ';'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var items = new List<ParsedMarkdownItem>();
        WorkItemKind? sectionKind = null;
        for (int index = bodyStart; index < lines.Length; index++)
        {
            string line = lines[index];
            Match heading = HeadingPattern().Match(line);
            if (heading.Success)
            {
                sectionKind = KindForHeading(heading.Groups[1].Value);
                continue;
            }

            Match task = TaskPattern().Match(line);
            if (task.Success)
            {
                string raw = task.Groups[2].Value.Trim();
                bool done = !string.IsNullOrWhiteSpace(task.Groups[1].Value);
                items.Add(BuildItem(
                    sectionKind ?? WorkItemKind.Task,
                    raw,
                    done ? WorkItemStatus.Done : InferStatus(raw),
                    index + 1,
                    relativePath));
                continue;
            }

            if (sectionKind is null or WorkItemKind.Task) continue;
            Match bullet = BulletPattern().Match(line);
            if (!bullet.Success) continue;
            string value = bullet.Groups[1].Value.Trim();
            if (value.StartsWith("[[", StringComparison.Ordinal) && value.EndsWith("]]", StringComparison.Ordinal))
                continue;
            items.Add(BuildItem(sectionKind.Value, value, DefaultStatus(sectionKind.Value), index + 1, relativePath));
        }

        return new ParsedMarkdownDocument(
            Path.GetFullPath(path),
            new Uri(Path.GetFullPath(path)).AbsoluteUri,
            relativePath.Replace(Path.DirectorySeparatorChar, '/'),
            title.Trim(),
            summary,
            frontmatter.GetValueOrDefault("status")?.Trim(' ', '"', '\'') ?? string.Empty,
            tags,
            links,
            webLinks,
            items,
            Hash(normalized),
            BuildExcerpt(normalized, bodyStart),
            modifiedAt ?? File.GetLastWriteTimeUtc(path));
    }

    private static ParsedMarkdownItem BuildItem(
        WorkItemKind kind,
        string raw,
        WorkItemStatus status,
        int line,
        string relativePath)
    {
        DateTimeOffset? dueAt = null;
        Match due = DuePattern().Match(raw);
        if (due.Success && DateTimeOffset.TryParse(due.Groups[1].Value, out DateTimeOffset parsed))
            dueAt = parsed;

        int priority = raw.Contains("⏫", StringComparison.Ordinal) ? 4
            : raw.Contains("🔼", StringComparison.Ordinal) ? 3
            : raw.Contains("🔽", StringComparison.Ordinal) ? 1
            : 2;
        string title = DueRemovalPattern().Replace(raw, string.Empty)
            .Replace("⏫", string.Empty, StringComparison.Ordinal)
            .Replace("🔼", string.Empty, StringComparison.Ordinal)
            .Replace("🔽", string.Empty, StringComparison.Ordinal);
        title = InlineTagPattern().Replace(title, string.Empty).Trim();
        string keyMaterial = $"{relativePath}|{kind}|{NormalizeKey(title)}";
        return new ParsedMarkdownItem(
            kind,
            title,
            raw,
            status,
            priority,
            status == WorkItemStatus.Done ? 100 : 0,
            dueAt,
            line,
            Hash(keyMaterial)[..24]);
    }

    private static Dictionary<string, string> ParseFrontmatter(string[] lines, out int bodyStart)
    {
        bodyStart = 0;
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (lines.Length == 0 || lines[0].Trim() != "---") return result;
        for (int index = 1; index < Math.Min(lines.Length, 200); index++)
        {
            if (lines[index].Trim() == "---")
            {
                bodyStart = index + 1;
                break;
            }
            int separator = lines[index].IndexOf(':');
            if (separator <= 0) continue;
            result[lines[index][..separator].Trim()] = lines[index][(separator + 1)..].Trim();
        }
        return result;
    }

    private static string? FindTitle(string[] lines, int start)
    {
        // Only a level-one heading names the document. Vaults that follow the
        // title-is-filename convention open with section headings ("## Purpose"),
        // which must fall through to the filename instead of naming every note
        // after its first section.
        for (int index = start; index < Math.Min(lines.Length, start + 80); index++)
        {
            Match match = TitleHeadingPattern().Match(lines[index]);
            if (match.Success) return match.Groups[1].Value.Trim();
        }
        return null;
    }

    private static string FindSummary(string[] lines, int start)
    {
        var paragraph = new List<string>();
        for (int index = start; index < Math.Min(lines.Length, start + 120); index++)
        {
            string line = lines[index].Trim();
            if (line.Length == 0)
            {
                if (paragraph.Count > 0) break;
                continue;
            }
            if (line.StartsWith('#') || line.StartsWith("```", StringComparison.Ordinal)
                || line.StartsWith("- ", StringComparison.Ordinal))
                continue;
            paragraph.Add(line);
            if (string.Join(' ', paragraph).Length >= 500) break;
        }
        return Truncate(string.Join(' ', paragraph), 600);
    }

    private static string BuildExcerpt(string content, int bodyStart)
    {
        string body = string.Join('\n', content.Split('\n').Skip(bodyStart));
        body = Regex.Replace(body, "```[\\s\\S]*?```", " ");
        body = Regex.Replace(body, "\\s+", " ").Trim();
        return Truncate(body, 2_000);
    }

    private static IReadOnlyList<string> ParseTags(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        string trimmed = value.Trim().Trim('[', ']');
        return trimmed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(tag => tag.Trim(' ', '"', '\'', '#').ToLowerInvariant())
            .Where(tag => tag.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Take(50)
            .ToArray();
    }

    private static WorkItemKind? KindForHeading(string value)
    {
        string heading = value.Trim().ToLowerInvariant();
        if (heading.Contains("goal", StringComparison.Ordinal)) return WorkItemKind.Goal;
        if (heading.Contains("milestone", StringComparison.Ordinal) || heading.Contains("phase", StringComparison.Ordinal))
            return WorkItemKind.Milestone;
        if (heading.Contains("decision", StringComparison.Ordinal)) return WorkItemKind.Decision;
        if (heading.Contains("risk", StringComparison.Ordinal)) return WorkItemKind.Risk;
        if (heading.Contains("blocker", StringComparison.Ordinal) || heading.Contains("blocked", StringComparison.Ordinal))
            return WorkItemKind.Blocker;
        if (heading.Contains("artifact", StringComparison.Ordinal) || heading.Contains("deliverable", StringComparison.Ordinal))
            return WorkItemKind.Artifact;
        if (heading.Contains("task", StringComparison.Ordinal) || heading.Contains("todo", StringComparison.Ordinal)
            || heading.Contains("next", StringComparison.Ordinal) || heading.Contains("roadmap", StringComparison.Ordinal))
            return WorkItemKind.Task;
        return null;
    }

    private static WorkItemStatus InferStatus(string value)
    {
        if (value.Contains("blocked", StringComparison.OrdinalIgnoreCase)) return WorkItemStatus.Blocked;
        if (value.Contains("in progress", StringComparison.OrdinalIgnoreCase)) return WorkItemStatus.InProgress;
        return WorkItemStatus.Ready;
    }

    private static WorkItemStatus DefaultStatus(WorkItemKind kind) => kind switch
    {
        WorkItemKind.Decision or WorkItemKind.Artifact => WorkItemStatus.Done,
        WorkItemKind.Risk => WorkItemStatus.Planned,
        WorkItemKind.Blocker => WorkItemStatus.Blocked,
        _ => WorkItemStatus.Ready,
    };

    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string NormalizeKey(string value) =>
        Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    private static string Truncate(string value, int maximum) =>
        value.Length <= maximum ? value : value[..maximum].TrimEnd() + "…";
}
