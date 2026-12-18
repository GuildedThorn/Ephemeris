namespace Ephemeris.Indexing;

public sealed record IndexingStats(
    int ProjectsSeen,
    int DocumentsSeen,
    int RepositoriesSeen,
    int EvidenceChanged,
    IReadOnlyList<string> Warnings)
{
    public static IndexingStats Empty { get; } = new(0, 0, 0, 0, []);

    public IndexingStats Merge(IndexingStats other) => new(
        ProjectsSeen + other.ProjectsSeen,
        DocumentsSeen + other.DocumentsSeen,
        RepositoriesSeen + other.RepositoriesSeen,
        EvidenceChanged + other.EvidenceChanged,
        Warnings.Concat(other.Warnings).Distinct(StringComparer.Ordinal).ToArray());
}

public sealed record GitRepositorySource(
    string Name,
    string Path,
    string? ProjectSlug,
    string? RepositoryUrl,
    IReadOnlyList<string> TestResultPaths);
