using System.Text.Json;
using Ephemeris.Models;
using Microsoft.Data.Sqlite;

namespace Ephemeris.Services;

public sealed partial class EphemerisStore
{
    public async Task InsertPulsePlanAsync(
        PulsePlanRecord plan,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO pulse_plans(
                id, actor, available_minutes, energy, mode, direction, project_filter,
                candidate_count, excluded_count, recommendations_json, generated_at)
            VALUES(
                $id, $actor, $availableMinutes, $energy, $mode, $direction, $projectFilter,
                $candidateCount, $excludedCount, $recommendations, $generatedAt);
            """;
        Add(command, "$id", plan.Id);
        Add(command, "$actor", plan.Actor);
        Add(command, "$availableMinutes", plan.AvailableMinutes);
        Add(command, "$energy", plan.Energy.ToString());
        Add(command, "$mode", plan.Mode.ToString());
        Add(command, "$direction", plan.Direction);
        Add(command, "$projectFilter", plan.ProjectFilter);
        Add(command, "$candidateCount", plan.CandidateCount);
        Add(command, "$excludedCount", plan.ExcludedCount);
        Add(command, "$recommendations", Serialize(plan.Recommendations));
        Add(command, "$generatedAt", Format(plan.GeneratedAt));
        await command.ExecuteNonQueryAsync(cancellationToken);
        await AppendEventAsync(plan.Id, null, "pulse.plan.created", plan.Actor,
            new
            {
                plan.Id,
                plan.AvailableMinutes,
                energy = plan.Energy.ToString(),
                mode = plan.Mode.ToString(),
                recommendations = plan.Recommendations.Count,
            }, cancellationToken);
    }

    public async Task<PulsePlanRecord?> GetPulsePlanAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM pulse_plans WHERE id = $id LIMIT 1;";
        Add(command, "$id", id);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadPulsePlan(reader) : null;
    }

    public async Task<PulsePlanRecord?> GetLatestPulsePlanAsync(
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM pulse_plans ORDER BY generated_at DESC LIMIT 1;";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadPulsePlan(reader) : null;
    }

    public async Task InsertPulseSessionAsync(
        PulseSessionRecord session,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO pulse_sessions(
                id, plan_id, recommendation_id, project_id, work_item_id, title, objective,
                status, energy, mode, available_minutes, planned_minutes, recommendation_score,
                context_markdown, context_agent_run_id, reconcile_agent_run_id,
                reconcile_proposal_id, log_proposal_id, outcome, closing_summary, created_by,
                started_at, target_end_at, paused_at, paused_seconds, completed_at,
                created_at, updated_at)
            VALUES(
                $id, $planId, $recommendationId, $projectId, $workItemId, $title, $objective,
                $status, $energy, $mode, $availableMinutes, $plannedMinutes, $recommendationScore,
                $contextMarkdown, $contextAgentRunId, $reconcileAgentRunId,
                $reconcileProposalId, $logProposalId, $outcome, $closingSummary, $createdBy,
                $startedAt, $targetEndAt, $pausedAt, $pausedSeconds, $completedAt,
                $createdAt, $updatedAt);
            """;
        AddPulseSessionParameters(command, session);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await AppendEventAsync(session.Id, session.ProjectId, "pulse.session.started", session.CreatedBy,
            new
            {
                session.Id,
                session.WorkItemId,
                session.Title,
                session.AvailableMinutes,
                energy = session.Energy.ToString(),
                mode = session.Mode.ToString(),
            }, cancellationToken);
    }

    public async Task<bool> UpdatePulseSessionAsync(
        PulseSessionRecord session,
        IReadOnlyCollection<PulseSessionStatus>? expectedStatuses = null,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        string guard = string.Empty;
        if (expectedStatuses is { Count: > 0 })
        {
            string[] parameters = expectedStatuses.Select((_, index) => "$expected" + index).ToArray();
            guard = " AND status IN (" + string.Join(", ", parameters) + ")";
            int index = 0;
            foreach (PulseSessionStatus status in expectedStatuses)
                Add(command, "$expected" + index++, status.ToString());
        }
        command.CommandText = """
            UPDATE pulse_sessions SET
                plan_id = $planId, recommendation_id = $recommendationId,
                project_id = $projectId, work_item_id = $workItemId,
                title = $title, objective = $objective, status = $status,
                energy = $energy, mode = $mode, available_minutes = $availableMinutes,
                planned_minutes = $plannedMinutes, recommendation_score = $recommendationScore,
                context_markdown = $contextMarkdown, context_agent_run_id = $contextAgentRunId,
                reconcile_agent_run_id = $reconcileAgentRunId,
                reconcile_proposal_id = $reconcileProposalId, log_proposal_id = $logProposalId,
                outcome = $outcome, closing_summary = $closingSummary,
                started_at = $startedAt, target_end_at = $targetEndAt,
                paused_at = $pausedAt, paused_seconds = $pausedSeconds,
                completed_at = $completedAt, updated_at = $updatedAt
            WHERE id = $id
            """ + guard + ";";
        AddPulseSessionParameters(command, session);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<PulseSessionRecord?> GetPulseSessionAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM pulse_sessions WHERE id = $id LIMIT 1;";
        Add(command, "$id", id);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadPulseSession(reader) : null;
    }

    public async Task<PulseSessionRecord?> GetActivePulseSessionAsync(
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM pulse_sessions
            WHERE status IN ('Preparing', 'Active', 'Paused', 'Completing')
            ORDER BY started_at DESC LIMIT 1;
            """;
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadPulseSession(reader) : null;
    }

    public async Task<IReadOnlyList<PulseSessionRecord>> ListActivePulseSessionsAsync(
        CancellationToken cancellationToken = default)
    {
        var result = new List<PulseSessionRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM pulse_sessions
            WHERE status IN ('Preparing', 'Active', 'Paused', 'Completing')
            ORDER BY started_at DESC LIMIT 100;
            """;
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadPulseSession(reader));
        return result;
    }

    public async Task<IReadOnlyList<PulseSessionRecord>> ListPulseSessionsAsync(
        int limit = 30,
        CancellationToken cancellationToken = default)
    {
        var result = new List<PulseSessionRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM pulse_sessions ORDER BY started_at DESC LIMIT $limit;
            """;
        Add(command, "$limit", Math.Clamp(limit, 1, 365));
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadPulseSession(reader));
        return result;
    }

    public async Task InsertPulseEntryAsync(
        PulseEntryRecord entry,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteTransaction transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using (SqliteCommand command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO pulse_entries(
                    id, session_id, project_id, kind, content, evidence_uri, created_by, created_at)
                VALUES($id, $sessionId, $projectId, $kind, $content, $evidenceUri, $createdBy, $createdAt);
                """;
            Add(command, "$id", entry.Id);
            Add(command, "$sessionId", entry.SessionId);
            Add(command, "$projectId", entry.ProjectId);
            Add(command, "$kind", entry.Kind.ToString());
            Add(command, "$content", entry.Content);
            Add(command, "$evidenceUri", entry.EvidenceUri);
            Add(command, "$createdBy", entry.CreatedBy);
            Add(command, "$createdAt", Format(entry.CreatedAt));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (SqliteCommand touch = connection.CreateCommand())
        {
            touch.Transaction = transaction;
            touch.CommandText = "UPDATE pulse_sessions SET updated_at = $updatedAt WHERE id = $id;";
            Add(touch, "$id", entry.SessionId);
            Add(touch, "$updatedAt", Format(entry.CreatedAt));
            await touch.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        await AppendEventAsync(entry.SessionId, entry.ProjectId,
            "pulse.entry." + entry.Kind.ToString().ToLowerInvariant(), entry.CreatedBy,
            new { entry.Id, entry.SessionId, entry.EvidenceUri }, cancellationToken);
    }

    public async Task<IReadOnlyList<PulseEntryRecord>> ListPulseEntriesAsync(
        string sessionId,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        var result = new List<PulseEntryRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM pulse_entries WHERE session_id = $sessionId
            ORDER BY created_at ASC LIMIT $limit;
            """;
        Add(command, "$sessionId", sessionId);
        Add(command, "$limit", Math.Clamp(limit, 1, 2_000));
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadPulseEntry(reader));
        return result;
    }

    private static PulsePlanRecord ReadPulsePlan(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Actor = reader.GetString(reader.GetOrdinal("actor")),
        AvailableMinutes = reader.GetInt32(reader.GetOrdinal("available_minutes")),
        Energy = ParseEnum<PulseEnergy>(reader.GetString(reader.GetOrdinal("energy"))),
        Mode = ParseEnum<PulseMode>(reader.GetString(reader.GetOrdinal("mode"))),
        Direction = reader.GetString(reader.GetOrdinal("direction")),
        ProjectFilter = ReadNullableString(reader, "project_filter"),
        CandidateCount = reader.GetInt32(reader.GetOrdinal("candidate_count")),
        ExcludedCount = reader.GetInt32(reader.GetOrdinal("excluded_count")),
        Recommendations = JsonSerializer.Deserialize<PulseRecommendation[]>(
            reader.GetString(reader.GetOrdinal("recommendations_json")), JsonOptions) ?? [],
        GeneratedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("generated_at"))),
    };

    private static PulseSessionRecord ReadPulseSession(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        PlanId = ReadNullableString(reader, "plan_id"),
        RecommendationId = ReadNullableString(reader, "recommendation_id"),
        ProjectId = reader.GetString(reader.GetOrdinal("project_id")),
        WorkItemId = ReadNullableString(reader, "work_item_id"),
        Title = reader.GetString(reader.GetOrdinal("title")),
        Objective = reader.GetString(reader.GetOrdinal("objective")),
        Status = ParseEnum<PulseSessionStatus>(reader.GetString(reader.GetOrdinal("status"))),
        Energy = ParseEnum<PulseEnergy>(reader.GetString(reader.GetOrdinal("energy"))),
        Mode = ParseEnum<PulseMode>(reader.GetString(reader.GetOrdinal("mode"))),
        AvailableMinutes = reader.GetInt32(reader.GetOrdinal("available_minutes")),
        PlannedMinutes = reader.GetInt32(reader.GetOrdinal("planned_minutes")),
        RecommendationScore = reader.GetInt32(reader.GetOrdinal("recommendation_score")),
        ContextMarkdown = reader.GetString(reader.GetOrdinal("context_markdown")),
        ContextAgentRunId = ReadNullableString(reader, "context_agent_run_id"),
        ReconcileAgentRunId = ReadNullableString(reader, "reconcile_agent_run_id"),
        ReconcileProposalId = ReadNullableString(reader, "reconcile_proposal_id"),
        LogProposalId = ReadNullableString(reader, "log_proposal_id"),
        Outcome = ReadNullableEnum<PulseOutcome>(reader, "outcome"),
        ClosingSummary = reader.GetString(reader.GetOrdinal("closing_summary")),
        CreatedBy = reader.GetString(reader.GetOrdinal("created_by")),
        StartedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("started_at"))),
        TargetEndAt = ParseDateTime(reader.GetString(reader.GetOrdinal("target_end_at"))),
        PausedAt = ReadNullableDate(reader, "paused_at"),
        PausedSeconds = reader.GetInt32(reader.GetOrdinal("paused_seconds")),
        CompletedAt = ReadNullableDate(reader, "completed_at"),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))),
        UpdatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("updated_at"))),
    };

    private static PulseEntryRecord ReadPulseEntry(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        SessionId = reader.GetString(reader.GetOrdinal("session_id")),
        ProjectId = reader.GetString(reader.GetOrdinal("project_id")),
        Kind = ParseEnum<PulseEntryKind>(reader.GetString(reader.GetOrdinal("kind"))),
        Content = reader.GetString(reader.GetOrdinal("content")),
        EvidenceUri = ReadNullableString(reader, "evidence_uri"),
        CreatedBy = reader.GetString(reader.GetOrdinal("created_by")),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))),
    };

    private static T? ReadNullableEnum<T>(SqliteDataReader reader, string column)
        where T : struct, Enum
    {
        string? value = ReadNullableString(reader, column);
        return value is not null && Enum.TryParse(value, ignoreCase: true, out T result)
            ? result : null;
    }

    private static void AddPulseSessionParameters(SqliteCommand command, PulseSessionRecord value)
    {
        Add(command, "$id", value.Id);
        Add(command, "$planId", value.PlanId);
        Add(command, "$recommendationId", value.RecommendationId);
        Add(command, "$projectId", value.ProjectId);
        Add(command, "$workItemId", value.WorkItemId);
        Add(command, "$title", value.Title);
        Add(command, "$objective", value.Objective);
        Add(command, "$status", value.Status.ToString());
        Add(command, "$energy", value.Energy.ToString());
        Add(command, "$mode", value.Mode.ToString());
        Add(command, "$availableMinutes", value.AvailableMinutes);
        Add(command, "$plannedMinutes", value.PlannedMinutes);
        Add(command, "$recommendationScore", value.RecommendationScore);
        Add(command, "$contextMarkdown", value.ContextMarkdown);
        Add(command, "$contextAgentRunId", value.ContextAgentRunId);
        Add(command, "$reconcileAgentRunId", value.ReconcileAgentRunId);
        Add(command, "$reconcileProposalId", value.ReconcileProposalId);
        Add(command, "$logProposalId", value.LogProposalId);
        Add(command, "$outcome", value.Outcome?.ToString());
        Add(command, "$closingSummary", value.ClosingSummary);
        Add(command, "$createdBy", value.CreatedBy);
        Add(command, "$startedAt", Format(value.StartedAt));
        Add(command, "$targetEndAt", Format(value.TargetEndAt));
        Add(command, "$pausedAt", value.PausedAt is null ? null : Format(value.PausedAt.Value));
        Add(command, "$pausedSeconds", value.PausedSeconds);
        Add(command, "$completedAt", value.CompletedAt is null ? null : Format(value.CompletedAt.Value));
        Add(command, "$createdAt", Format(value.CreatedAt));
        Add(command, "$updatedAt", Format(value.UpdatedAt));
    }
}
