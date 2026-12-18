using System;
using System.Collections.Generic;

namespace Celestial.Ephemeris;

public sealed record EphemerisSnapshot
{
    public int Schema { get; init; }
    public long Revision { get; init; }
    public DateTimeOffset GeneratedAt { get; init; }
    public IReadOnlyList<ProjectSystem> Systems { get; init; } = [];
}

public sealed record ProjectSystem
{
    public ProjectInfo Project { get; init; } = new();
    public ProjectMetrics Metrics { get; init; } = new();
    public IReadOnlyList<ProjectBody> Bodies { get; init; } = [];
    public IReadOnlyList<ProjectPath> Paths { get; init; } = [];
    public IReadOnlyList<AgentActivity> ActiveAgents { get; init; } = [];
    public IReadOnlyList<PulseActivity> ActivePulse { get; init; } = [];
}

public sealed record ProjectInfo
{
    public string Id { get; init; } = "";
    public string Slug { get; init; } = "";
    public string Name { get; init; } = "";
    public string Summary { get; init; } = "";
    public string Status { get; init; } = "unknown";
    public string Health { get; init; } = "unknown";
    public string? Branch { get; init; }
}

public sealed record ProjectMetrics
{
    public int Goals { get; init; }
    public int Milestones { get; init; }
    public int OpenTasks { get; init; }
    public int CompletedTasks { get; init; }
    public int Blockers { get; init; }
    public int Risks { get; init; }
    public int Decisions { get; init; }
    public int Evidence { get; init; }
    public int Progress { get; init; }
}

public sealed record ProjectBody
{
    public string Id { get; init; } = "";
    public string? ParentId { get; init; }
    public string Kind { get; init; } = "task";
    public string Title { get; init; } = "";
    public string Status { get; init; } = "ready";
    public int Priority { get; init; }
    public int Progress { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public string? SourceUri { get; init; }
    public int? SourceLine { get; init; }
}

public sealed record ProjectPath
{
    public string FromId { get; init; } = "";
    public string ToId { get; init; } = "";
    public string Kind { get; init; } = "relatesTo";
    public string Summary { get; init; } = "";
}

public sealed record AgentActivity
{
    public string Id { get; init; } = "";
    public string Operation { get; init; } = "";
    public string Model { get; init; } = "";
    public DateTimeOffset FinishedAt { get; init; }
}

public sealed record PulseActivity
{
    public string Id { get; init; } = "";
    public string? WorkItemId { get; init; }
    public string Title { get; init; } = "";
    public string Status { get; init; } = "active";
    public string Energy { get; init; } = "medium";
    public string Mode { get; init; } = "balanced";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset TargetEndAt { get; init; }
}

public sealed record ProjectGraph
{
    public ProjectInfo Project { get; init; } = new();
    public IReadOnlyList<ProjectBody> Nodes { get; init; } = [];
    public IReadOnlyList<ProjectPath> Edges { get; init; } = [];
    public IReadOnlyList<ProjectEvidence> Evidence { get; init; } = [];
    public IReadOnlyList<AgentActivity> AgentRuns { get; init; } = [];
}

public sealed record ProjectEvidence
{
    public string Kind { get; init; } = "manual";
    public string Title { get; init; } = "";
    public string Summary { get; init; } = "";
    public string SourceUri { get; init; } = "";
    public string? SourceRef { get; init; }
    public DateTimeOffset ObservedAt { get; init; }
}
