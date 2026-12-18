using Ephemeris.Indexing;
using Ephemeris.Models;
using Ephemeris.Services;
using Xunit;

namespace Ephemeris.Tests;

public sealed class ProjectMemoryTests
{
    [Fact]
    public void MarkdownParserExtractsTypedWorkAndProvenance()
    {
        const string markdown = """
            ---
            summary: Build trustworthy project memory.
            tags: [ephemeris, llm]
            ---
            # Ephemeris

            ## Goals
            - Make agent work durable

            ## Milestones
            - Ship the evidence graph

            ## Tasks
            - [ ] Reconcile plan against tests ⏫ 📅 2030-02-03 #next
            - [x] Define the SQLite schema

            ## Risks
            - Uncited model output

            Related to [[Celestial]] and https://github.com/example/project.
            """;
        ParsedMarkdownDocument result = MarkdownKnowledgeParser.Parse(
            "/tmp/Ephemeris.md", markdown, "07 Projects/Ephemeris.md",
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

        Assert.Equal("Ephemeris", result.Title);
        Assert.Equal("Build trustworthy project memory.", result.Summary);
        Assert.Contains("Celestial", result.WikiLinks);
        Assert.Contains(result.Items, item => item.Kind == WorkItemKind.Goal);
        Assert.Contains(result.Items, item => item.Kind == WorkItemKind.Milestone);
        ParsedMarkdownItem task = Assert.Single(result.Items,
            item => item.Title == "Reconcile plan against tests");
        Assert.Equal(4, task.Priority);
        Assert.Equal(DateTimeOffset.Parse("2030-02-03"), task.DueAt);
        Assert.True(task.Line > 0);
        Assert.NotEmpty(task.SourceKey);
    }

    [Fact]
    public void MarkdownParserFallsBackToFilenameWhenNoteHasNoLevelOneHeading()
    {
        const string markdown = """
            ---
            summary: Overview note in a title-is-filename vault.
            tags: [projects]
            ---

            ## Purpose

            Section headings must not become the document title.

            ## Tasks
            - [ ] Something
            """;
        ParsedMarkdownDocument result = MarkdownKnowledgeParser.Parse(
            "/tmp/vr-brain - Overview.md", markdown,
            "07 Projects/vr-brain/vr-brain - Overview.md",
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

        Assert.Equal("vr-brain - Overview", result.Title);
    }

    [Fact]
    public void LineDiffPreservesReviewableAdditionsAndRemovals()
    {
        string diff = LineDiff.Create("# Plan\nold task", "# Plan\nnew task\ndecision");
        Assert.Contains("-old task", diff);
        Assert.Contains("+new task", diff);
        Assert.Contains("+decision", diff);
    }

    [Fact]
    public void FeatureAdditionPreservesExistingPlanAndAppendsOnlyNewCitedTasks()
    {
        const string before = """
            # Celestial plan

            <!-- ephemeris:plan:start -->
            ## Milestone 1 — Establish truth

            - [ ] Confirm the current test baseline [E1].
            <!-- ephemeris:plan:end -->
            """;
        const string generated = """
            ## Goals

            - [ ] This replacement goal must not be copied [E1].

            ## Tasks — Feature candidates

            - [ ] Confirm the current test baseline [W4].
              - Already tracked and must be de-duplicated [E1].

            - [ ] Another already-tracked graph task [E3].
              - It is tracked outside the target plan [E3].

            - [ ] Add a spatial accessibility navigator [E2].
              - User value: keyboard-only navigation [E2].
              - Acceptance: every graph node is reachable without a pointer [W7].

            - [ ] Uncited candidate is not safe to auto-add
              - This block has no evidence.
            """;

        string? after = ProposalService.BuildFeatureAddition(
            before, generated, ["Another already-tracked graph task [W9]."]);

        Assert.NotNull(after);
        int marker = before.IndexOf("<!-- ephemeris:plan:end -->", StringComparison.Ordinal);
        Assert.StartsWith(before[..marker], after, StringComparison.Ordinal);
        Assert.EndsWith(before[marker..], after, StringComparison.Ordinal);
        Assert.Contains("## Tasks — Feature candidates", after);
        Assert.Contains("Add a spatial accessibility navigator [E2]", after);
        Assert.DoesNotContain("replacement goal", after, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("[W4]", after, StringComparison.Ordinal);
        Assert.DoesNotContain("Another already-tracked", after, StringComparison.Ordinal);
        Assert.DoesNotContain("Uncited candidate", after, StringComparison.Ordinal);
    }

    [Fact]
    public void FeatureAdditionReturnsNoMutationWhenEveryCandidateIsAlreadyTracked()
    {
        const string before = """
            <!-- ephemeris:plan:start -->
            ## Tasks
            - [ ] Existing task [E1].
            <!-- ephemeris:plan:end -->
            """;
        const string generated = """
            ## Tasks — Feature candidates
            - [ ] Existing task [W2].
              - Evidence changed, but the task did not [W2].
            """;

        Assert.Null(ProposalService.BuildFeatureAddition(before, generated));
    }

    [Theory]
    [InlineData("Sky Destroyer", "sky-destroyer")]
    [InlineData("  VR Brain / Celestial  ", "vr-brain-celestial")]
    public void SlugsAreStableAndUrlSafe(string input, string expected) =>
        Assert.Equal(expected, EphemerisStore.Slugify(input));
}
