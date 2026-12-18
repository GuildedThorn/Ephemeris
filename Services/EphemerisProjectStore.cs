using System.Text.Json;
using Ephemeris.Models;
using Microsoft.Data.Sqlite;

namespace Ephemeris.Services;

public sealed partial class EphemerisStore
{
    // ───────────────────────── Projects ─────────────────────────

    public async Task<IReadOnlyList<ProjectRecord>> ListProjectsAsync(
        bool includeArchived = false,
        CancellationToken cancellationToken = default)
    {
        var result = new List<ProjectRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = includeArchived
            ? "SELECT * FROM projects ORDER BY status = 'Active' DESC, updated_at DESC, name;"
            : "SELECT * FROM projects WHERE status <> 'Archived' ORDER BY status = 'Active' DESC, updated_at DESC, name;";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadProject(reader));
        return result;
    }

    public Task<ProjectRecord?> GetProjectAsync(
        string id,
        CancellationToken cancellationToken = default) =>
        GetProjectByColumnAsync("id", id, cancellationToken);

    public Task<ProjectRecord?> GetProjectBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default) =>
        GetProjectByColumnAsync("slug", slug, cancellationToken);

    private async Task<ProjectRecord?> GetProjectByColumnAsync(
        string column,
        string value,
        CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM projects WHERE {column} = $value COLLATE NOCASE LIMIT 1;";
        Add(command, "$value", value);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadProject(reader) : null;
    }

    public async Task<ProjectRecord> CreateProjectAsync(
        CreateProjectRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var project = new ProjectRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Slug = Slugify(request.Name),
            Name = request.Name.Trim(),
            Summary = request.Summary.Trim(),
            Status = request.Status,
            Health = ProjectHealth.Unknown,
            PrimarySourcePath = NormalizeOptionalPath(request.PrimarySourcePath),
            RepositoryPath = NormalizeOptionalPath(request.RepositoryPath),
            RepositoryUrl = Clean(request.RepositoryUrl),
            Tags = NormalizeTags(request.Tags),
            CreatedAt = now,
            UpdatedAt = now,
            LastActivityAt = now,
        };

        await InsertProjectAsync(project, cancellationToken);
        await AppendEventAsync(
            project.Id, project.Id, "project.created", actor,
            new { project.Id, project.Slug, project.Name }, cancellationToken);
        return project;
    }

    public async Task<ProjectRecord> UpsertIndexedProjectAsync(
        ProjectRecord candidate,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO projects (
                id, slug, name, summary, status, health, primary_source_path,
                repository_path, repository_url, branch, tags_json, created_at,
                updated_at, last_activity_at)
            VALUES (
                $id, $slug, $name, $summary, $status, $health, $primarySource,
                $repositoryPath, $repositoryUrl, $branch, $tags, $createdAt,
                $updatedAt, $lastActivityAt)
            ON CONFLICT(slug) DO UPDATE SET
                name = excluded.name,
                summary = CASE WHEN excluded.summary <> '' THEN excluded.summary ELSE projects.summary END,
                status = CASE WHEN projects.status IN ('Archived', 'Complete') THEN projects.status ELSE excluded.status END,
                primary_source_path = COALESCE(excluded.primary_source_path, projects.primary_source_path),
                repository_path = COALESCE(excluded.repository_path, projects.repository_path),
                repository_url = COALESCE(excluded.repository_url, projects.repository_url),
                branch = COALESCE(excluded.branch, projects.branch),
                tags_json = CASE WHEN excluded.tags_json <> '[]' THEN excluded.tags_json ELSE projects.tags_json END,
                updated_at = excluded.updated_at,
                last_activity_at = COALESCE(excluded.last_activity_at, projects.last_activity_at);
            """;
        AddProjectParameters(command, candidate);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return await GetProjectBySlugAsync(candidate.Slug, cancellationToken)
            ?? throw new InvalidOperationException("Indexed project disappeared after upsert.");
    }

    public async Task<ProjectRecord?> UpdateProjectAsync(
        string id,
        UpdateProjectRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ProjectRecord? current = await GetProjectAsync(id, cancellationToken);
        if (current is null) return null;

        ProjectRecord updated = current with
        {
            Name = request.Name?.Trim() ?? current.Name,
            Summary = request.Summary?.Trim() ?? current.Summary,
            Status = request.Status ?? current.Status,
            Health = request.Health ?? current.Health,
            PrimarySourcePath = request.PrimarySourcePath is null
                ? current.PrimarySourcePath
                : NormalizeOptionalPath(request.PrimarySourcePath),
            RepositoryPath = request.RepositoryPath is null
                ? current.RepositoryPath
                : NormalizeOptionalPath(request.RepositoryPath),
            RepositoryUrl = request.RepositoryUrl is null
                ? current.RepositoryUrl
                : Clean(request.RepositoryUrl),
            Tags = request.Tags is null ? current.Tags : NormalizeTags(request.Tags),
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE projects SET
                name = $name, summary = $summary, status = $status, health = $health,
                primary_source_path = $primarySource, repository_path = $repositoryPath,
                repository_url = $repositoryUrl, tags_json = $tags, updated_at = $updatedAt
            WHERE id = $id;
            """;
        AddProjectParameters(command, updated);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await AppendEventAsync(id, id, "project.updated", actor,
            new { before = current, after = updated }, cancellationToken);
        return updated;
    }

    public async Task UpdateProjectRepositoryAsync(
        string id,
        string? repositoryPath,
        string? repositoryUrl,
        string? branch,
        DateTimeOffset? lastActivityAt,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE projects SET
                repository_path = COALESCE($repositoryPath, repository_path),
                repository_url = COALESCE($repositoryUrl, repository_url),
                branch = COALESCE($branch, branch),
                last_activity_at = COALESCE($lastActivityAt, last_activity_at),
                updated_at = $updatedAt
            WHERE id = $id;
            """;
        Add(command, "$id", id);
        Add(command, "$repositoryPath", NormalizeOptionalPath(repositoryPath));
        Add(command, "$repositoryUrl", Clean(repositoryUrl));
        Add(command, "$branch", Clean(branch));
        Add(command, "$lastActivityAt", lastActivityAt is null ? null : Format(lastActivityAt.Value));
        Add(command, "$updatedAt", Format(DateTimeOffset.UtcNow));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task InsertProjectAsync(ProjectRecord project, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO projects (
                id, slug, name, summary, status, health, primary_source_path,
                repository_path, repository_url, branch, tags_json, created_at,
                updated_at, last_activity_at)
            VALUES (
                $id, $slug, $name, $summary, $status, $health, $primarySource,
                $repositoryPath, $repositoryUrl, $branch, $tags, $createdAt,
                $updatedAt, $lastActivityAt);
            """;
        AddProjectParameters(command, project);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // ───────────────────────── Work items ─────────────────────────

    public async Task<IReadOnlyList<WorkItemRecord>> ListWorkItemsAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        var result = new List<WorkItemRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM work_items WHERE project_id = $projectId
            ORDER BY
                CASE status WHEN 'InProgress' THEN 0 WHEN 'Blocked' THEN 1
                    WHEN 'Ready' THEN 2 WHEN 'Planned' THEN 3 ELSE 4 END,
                priority DESC, due_at IS NULL, due_at, updated_at DESC;
            """;
        Add(command, "$projectId", projectId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadWorkItem(reader));
        return result;
    }

    public async Task<WorkItemRecord?> GetWorkItemAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM work_items WHERE id = $id LIMIT 1;";
        Add(command, "$id", id);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadWorkItem(reader) : null;
    }

    public async Task<WorkItemRecord> CreateWorkItemAsync(
        string projectId,
        CreateWorkItemRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var item = new WorkItemRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            ProjectId = projectId,
            ParentId = Clean(request.ParentId),
            Kind = request.Kind,
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            Status = request.Status,
            Priority = request.Priority,
            Progress = request.Status == WorkItemStatus.Done ? 100 : request.Progress,
            DueAt = request.DueAt,
            Origin = "manual",
            CreatedAt = now,
            UpdatedAt = now,
        };
        await InsertWorkItemAsync(item, null, cancellationToken);
        await AppendEventAsync(item.Id, projectId, "work-item.created", actor, item, cancellationToken);
        return item;
    }

    public async Task<WorkItemRecord?> UpdateWorkItemAsync(
        string id,
        UpdateWorkItemRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        WorkItemRecord? current = await GetWorkItemAsync(id, cancellationToken);
        if (current is null) return null;
        WorkItemStatus status = request.Status ?? current.Status;
        var updated = current with
        {
            Title = request.Title?.Trim() ?? current.Title,
            Description = request.Description?.Trim() ?? current.Description,
            Status = status,
            Priority = request.Priority ?? current.Priority,
            Progress = status == WorkItemStatus.Done
                ? 100
                : request.Progress ?? current.Progress,
            DueAt = request.ClearDueAt ? null : request.DueAt ?? current.DueAt,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE work_items SET
                title = $title, description = $description, status = $status,
                priority = $priority, progress = $progress, due_at = $dueAt,
                updated_at = $updatedAt
            WHERE id = $id;
            """;
        AddWorkItemParameters(command, updated);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await AppendEventAsync(id, current.ProjectId, "work-item.updated", actor,
            new { before = current, after = updated }, cancellationToken);
        return updated;
    }

    public async Task<bool> DeleteWorkItemAsync(
        string id,
        string actor,
        CancellationToken cancellationToken = default)
    {
        WorkItemRecord? current = await GetWorkItemAsync(id, cancellationToken);
        if (current is null) return false;
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM work_items WHERE id = $id;";
        Add(command, "$id", id);
        bool removed = await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        if (removed)
            await AppendEventAsync(id, current.ProjectId, "work-item.deleted", actor, current, cancellationToken);
        return removed;
    }

    public async Task ReplaceIndexedWorkItemsAsync(
        string projectId,
        string sourceUri,
        string origin,
        IReadOnlyList<WorkItemRecord> items,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteTransaction transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using (SqliteCommand delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = """
                DELETE FROM work_items
                WHERE project_id = $projectId AND source_uri = $sourceUri AND origin = $origin;
                """;
            Add(delete, "$projectId", projectId);
            Add(delete, "$sourceUri", sourceUri);
            Add(delete, "$origin", origin);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (WorkItemRecord item in items)
            await InsertWorkItemAsync(item, transaction, cancellationToken, connection);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task InsertWorkItemAsync(
        WorkItemRecord item,
        SqliteTransaction? transaction,
        CancellationToken cancellationToken,
        SqliteConnection? existingConnection = null)
    {
        bool ownsConnection = existingConnection is null;
        SqliteConnection connection = existingConnection ?? await OpenAsync(cancellationToken);
        try
        {
            await using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO work_items (
                    id, project_id, parent_id, kind, title, description, status,
                    priority, progress, due_at, source_uri, source_line, source_key,
                    origin, created_at, updated_at)
                VALUES (
                    $id, $projectId, $parentId, $kind, $title, $description, $status,
                    $priority, $progress, $dueAt, $sourceUri, $sourceLine, $sourceKey,
                    $origin, $createdAt, $updatedAt);
                """;
            AddWorkItemParameters(command, item);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            if (ownsConnection) await connection.DisposeAsync();
        }
    }

    // ───────────────────────── Relationships ─────────────────────────

    public async Task<IReadOnlyList<RelationshipRecord>> ListRelationshipsAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        var result = new List<RelationshipRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM relationships WHERE project_id = $projectId ORDER BY created_at;";
        Add(command, "$projectId", projectId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadRelationship(reader));
        return result;
    }

    public async Task<RelationshipRecord> CreateRelationshipAsync(
        string projectId,
        CreateRelationshipRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var value = new RelationshipRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            ProjectId = projectId,
            FromId = request.FromId,
            ToId = request.ToId,
            Kind = request.Kind,
            Summary = request.Summary.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO relationships(id, project_id, from_id, to_id, kind, summary, created_at)
            VALUES($id, $projectId, $fromId, $toId, $kind, $summary, $createdAt)
            ON CONFLICT(project_id, from_id, to_id, kind) DO UPDATE SET summary = excluded.summary;
            """;
        Add(command, "$id", value.Id);
        Add(command, "$projectId", projectId);
        Add(command, "$fromId", value.FromId);
        Add(command, "$toId", value.ToId);
        Add(command, "$kind", value.Kind.ToString());
        Add(command, "$summary", value.Summary);
        Add(command, "$createdAt", Format(value.CreatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken);
        await AppendEventAsync(value.Id, projectId, "relationship.created", actor, value, cancellationToken);
        return value;
    }

    // ───────────────────────── Evidence ─────────────────────────

    public async Task<IReadOnlyList<EvidenceRecord>> ListEvidenceAsync(
        string projectId,
        int limit = 250,
        CancellationToken cancellationToken = default)
    {
        var result = new List<EvidenceRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM evidence WHERE project_id = $projectId
            ORDER BY observed_at DESC, indexed_at DESC LIMIT $limit;
            """;
        Add(command, "$projectId", projectId);
        Add(command, "$limit", Math.Clamp(limit, 1, 2_000));
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadEvidence(reader));
        return result;
    }

    public async Task<bool> UpsertEvidenceAsync(
        EvidenceRecord value,
        string actor = "indexer",
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteTransaction transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        string? previousHash;
        await using (SqliteCommand find = connection.CreateCommand())
        {
            find.Transaction = transaction;
            find.CommandText = """
                SELECT content_hash FROM evidence
                WHERE project_id = $projectId AND kind = $kind
                    AND source_uri = $sourceUri AND source_ref = $sourceRef;
                """;
            Add(find, "$projectId", value.ProjectId);
            Add(find, "$kind", value.Kind.ToString());
            Add(find, "$sourceUri", value.SourceUri);
            Add(find, "$sourceRef", value.SourceRef ?? string.Empty);
            previousHash = await find.ExecuteScalarAsync(cancellationToken) as string;
        }

        bool changed = !string.Equals(previousHash, value.ContentHash, StringComparison.Ordinal);
        await using (SqliteCommand upsert = connection.CreateCommand())
        {
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO evidence(
                    id, project_id, kind, title, summary, source_uri, source_ref,
                    content_hash, metadata_json, observed_at, indexed_at)
                VALUES(
                    $id, $projectId, $kind, $title, $summary, $sourceUri, $sourceRef,
                    $contentHash, $metadataJson, $observedAt, $indexedAt)
                ON CONFLICT(project_id, kind, source_uri, source_ref) DO UPDATE SET
                    title = excluded.title,
                    summary = excluded.summary,
                    content_hash = excluded.content_hash,
                    metadata_json = excluded.metadata_json,
                    observed_at = excluded.observed_at,
                    indexed_at = excluded.indexed_at;
                """;
            AddEvidenceParameters(upsert, value);
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }

        if (changed)
        {
            await using SqliteCommand eventCommand = connection.CreateCommand();
            eventCommand.Transaction = transaction;
            eventCommand.CommandText = """
                INSERT INTO project_events(stream_id, project_id, kind, actor, payload_json, created_at)
                VALUES($streamId, $projectId, $kind, $actor, $payload, $createdAt);
                """;
            Add(eventCommand, "$streamId", value.Id);
            Add(eventCommand, "$projectId", value.ProjectId);
            Add(eventCommand, "$kind", "evidence.observed");
            Add(eventCommand, "$actor", actor);
            Add(eventCommand, "$payload", Serialize(new
            {
                value.Id,
                kind = value.Kind.ToString(),
                value.Title,
                value.SourceUri,
                value.SourceRef,
                value.ContentHash,
            }));
            Add(eventCommand, "$createdAt", Format(DateTimeOffset.UtcNow));
            await eventCommand.ExecuteNonQueryAsync(cancellationToken);

            await using SqliteCommand touch = connection.CreateCommand();
            touch.Transaction = transaction;
            touch.CommandText = """
                UPDATE projects SET updated_at = $now,
                    last_activity_at = CASE
                        WHEN last_activity_at IS NULL OR last_activity_at < $observedAt
                        THEN $observedAt ELSE last_activity_at END
                WHERE id = $projectId;
                """;
            Add(touch, "$projectId", value.ProjectId);
            Add(touch, "$now", Format(DateTimeOffset.UtcNow));
            Add(touch, "$observedAt", Format(value.ObservedAt));
            await touch.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return changed;
    }

    // ───────────────────────── Events and memory ─────────────────────────

    public async Task AppendEventAsync<T>(
        string streamId,
        string? projectId,
        string kind,
        string actor,
        T payload,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO project_events(stream_id, project_id, kind, actor, payload_json, created_at)
            VALUES($streamId, $projectId, $kind, $actor, $payload, $createdAt);
            """;
        Add(command, "$streamId", streamId);
        Add(command, "$projectId", projectId);
        Add(command, "$kind", kind);
        Add(command, "$actor", actor);
        Add(command, "$payload", Serialize(payload));
        Add(command, "$createdAt", Format(DateTimeOffset.UtcNow));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectEventRecord>> ListRecentEventsAsync(
        string? projectId = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var result = new List<ProjectEventRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = projectId is null
            ? "SELECT * FROM project_events ORDER BY sequence DESC LIMIT $limit;"
            : "SELECT * FROM project_events WHERE project_id = $projectId ORDER BY sequence DESC LIMIT $limit;";
        Add(command, "$projectId", projectId);
        Add(command, "$limit", Math.Clamp(limit, 1, 1_000));
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadEvent(reader));
        return result;
    }

    public async Task InsertAgentRunAsync(
        AgentRunRecord run,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO agent_runs(
                id, project_id, operation, provider, model, prompt, response,
                evidence_ids_json, used_fallback, input_tokens, output_tokens,
                started_at, finished_at)
            VALUES(
                $id, $projectId, $operation, $provider, $model, $prompt, $response,
                $evidenceIds, $usedFallback, $inputTokens, $outputTokens,
                $startedAt, $finishedAt);
            """;
        Add(command, "$id", run.Id);
        Add(command, "$projectId", run.ProjectId);
        Add(command, "$operation", run.Operation);
        Add(command, "$provider", run.Provider);
        Add(command, "$model", run.Model);
        Add(command, "$prompt", run.Prompt);
        Add(command, "$response", run.Response);
        Add(command, "$evidenceIds", Serialize(run.EvidenceIds));
        Add(command, "$usedFallback", run.UsedFallback ? 1 : 0);
        Add(command, "$inputTokens", run.InputTokens);
        Add(command, "$outputTokens", run.OutputTokens);
        Add(command, "$startedAt", Format(run.StartedAt));
        Add(command, "$finishedAt", Format(run.FinishedAt));
        await command.ExecuteNonQueryAsync(cancellationToken);
        await AppendEventAsync(run.Id, run.ProjectId, "agent-run.completed", "ephemeris",
            new { run.Id, run.Operation, run.Provider, run.Model, run.UsedFallback }, cancellationToken);
    }

    public async Task<IReadOnlyList<AgentRunRecord>> ListAgentRunsAsync(
        string projectId,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var result = new List<AgentRunRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM agent_runs WHERE project_id = $projectId ORDER BY finished_at DESC LIMIT $limit;";
        Add(command, "$projectId", projectId);
        Add(command, "$limit", Math.Clamp(limit, 1, 250));
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadAgentRun(reader));
        return result;
    }

    // ───────────────────────── Proposals ─────────────────────────

    public async Task InsertProposalAsync(
        ProposalRecord proposal,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO proposals(
                id, project_id, kind, status, title, summary, target_path, base_hash,
                before_content, after_content, diff, agent_run_id, created_by,
                created_at, reviewed_at, review_message)
            VALUES(
                $id, $projectId, $kind, $status, $title, $summary, $targetPath, $baseHash,
                $beforeContent, $afterContent, $diff, $agentRunId, $createdBy,
                $createdAt, $reviewedAt, $reviewMessage);
            """;
        AddProposalParameters(command, proposal);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await AppendEventAsync(proposal.Id, proposal.ProjectId, "proposal.created", proposal.CreatedBy,
            new { proposal.Id, kind = proposal.Kind.ToString(), proposal.Title, proposal.TargetPath },
            cancellationToken);
    }

    public async Task<IReadOnlyList<ProposalRecord>> ListProposalsAsync(
        ProposalStatus? status = null,
        string? projectId = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var result = new List<ProposalRecord>();
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        var where = new List<string>();
        if (status is not null) where.Add("status = $status");
        if (projectId is not null) where.Add("project_id = $projectId");
        command.CommandText = $"SELECT * FROM proposals {(where.Count == 0 ? "" : "WHERE " + string.Join(" AND ", where))} ORDER BY created_at DESC LIMIT $limit;";
        if (status is not null) Add(command, "$status", status.Value.ToString());
        if (projectId is not null) Add(command, "$projectId", projectId);
        Add(command, "$limit", Math.Clamp(limit, 1, 1_000));
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadProposal(reader));
        return result;
    }

    public async Task<ProposalRecord?> GetProposalAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM proposals WHERE id = $id LIMIT 1;";
        Add(command, "$id", id);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadProposal(reader) : null;
    }

    public async Task<ProposalRecord?> ReviewProposalAsync(
        string id,
        ProposalStatus status,
        string actor,
        string? message,
        CancellationToken cancellationToken = default)
    {
        ProposalRecord? current = await GetProposalAsync(id, cancellationToken);
        if (current is null) return null;
        DateTimeOffset reviewedAt = DateTimeOffset.UtcNow;
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE proposals SET status = $status, reviewed_at = $reviewedAt,
                review_message = $reviewMessage WHERE id = $id;
            """;
        Add(command, "$id", id);
        Add(command, "$status", status.ToString());
        Add(command, "$reviewedAt", Format(reviewedAt));
        Add(command, "$reviewMessage", Clean(message));
        await command.ExecuteNonQueryAsync(cancellationToken);
        ProposalRecord updated = current with
        {
            Status = status,
            ReviewedAt = reviewedAt,
            ReviewMessage = Clean(message),
        };
        await AppendEventAsync(id, current.ProjectId, $"proposal.{status.ToString().ToLowerInvariant()}",
            actor, new { id, message }, cancellationToken);
        return updated;
    }

    public async Task<int> CountPendingProposalsAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM proposals WHERE status = 'Pending';";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    // ───────────────────────── Index runs ─────────────────────────

    public async Task InsertIndexRunAsync(IndexRunRecord run, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO index_runs(
                id, trigger_name, status, projects_seen, documents_seen,
                repositories_seen, evidence_changed, warnings_json, started_at, finished_at)
            VALUES(
                $id, $trigger, $status, $projectsSeen, $documentsSeen,
                $repositoriesSeen, $evidenceChanged, $warnings, $startedAt, $finishedAt);
            """;
        AddIndexRunParameters(command, run);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateIndexRunAsync(IndexRunRecord run, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE index_runs SET
                status = $status, projects_seen = $projectsSeen,
                documents_seen = $documentsSeen, repositories_seen = $repositoriesSeen,
                evidence_changed = $evidenceChanged, warnings_json = $warnings,
                finished_at = $finishedAt
            WHERE id = $id;
            """;
        AddIndexRunParameters(command, run);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IndexRunRecord?> GetLatestIndexRunAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM index_runs ORDER BY started_at DESC LIMIT 1;";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadIndexRun(reader) : null;
    }

    // ───────────────────────── Mapping ─────────────────────────

    private static ProjectRecord ReadProject(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Slug = reader.GetString(reader.GetOrdinal("slug")),
        Name = reader.GetString(reader.GetOrdinal("name")),
        Summary = reader.GetString(reader.GetOrdinal("summary")),
        Status = ParseEnum<ProjectStatus>(reader.GetString(reader.GetOrdinal("status"))),
        Health = ParseEnum<ProjectHealth>(reader.GetString(reader.GetOrdinal("health"))),
        PrimarySourcePath = ReadNullableString(reader, "primary_source_path"),
        RepositoryPath = ReadNullableString(reader, "repository_path"),
        RepositoryUrl = ReadNullableString(reader, "repository_url"),
        Branch = ReadNullableString(reader, "branch"),
        Tags = DeserializeReadOnlyList(reader.GetString(reader.GetOrdinal("tags_json"))),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))),
        UpdatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("updated_at"))),
        LastActivityAt = ReadNullableDate(reader, "last_activity_at"),
    };

    private static WorkItemRecord ReadWorkItem(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        ProjectId = reader.GetString(reader.GetOrdinal("project_id")),
        ParentId = ReadNullableString(reader, "parent_id"),
        Kind = ParseEnum<WorkItemKind>(reader.GetString(reader.GetOrdinal("kind"))),
        Title = reader.GetString(reader.GetOrdinal("title")),
        Description = reader.GetString(reader.GetOrdinal("description")),
        Status = ParseEnum<WorkItemStatus>(reader.GetString(reader.GetOrdinal("status"))),
        Priority = reader.GetInt32(reader.GetOrdinal("priority")),
        Progress = reader.GetInt32(reader.GetOrdinal("progress")),
        DueAt = ReadNullableDate(reader, "due_at"),
        SourceUri = ReadNullableString(reader, "source_uri"),
        SourceLine = reader.IsDBNull(reader.GetOrdinal("source_line"))
            ? null : reader.GetInt32(reader.GetOrdinal("source_line")),
        SourceKey = ReadNullableString(reader, "source_key"),
        Origin = reader.GetString(reader.GetOrdinal("origin")),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))),
        UpdatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("updated_at"))),
    };

    private static RelationshipRecord ReadRelationship(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        ProjectId = reader.GetString(reader.GetOrdinal("project_id")),
        FromId = reader.GetString(reader.GetOrdinal("from_id")),
        ToId = reader.GetString(reader.GetOrdinal("to_id")),
        Kind = ParseEnum<RelationshipKind>(reader.GetString(reader.GetOrdinal("kind"))),
        Summary = reader.GetString(reader.GetOrdinal("summary")),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))),
    };

    private static EvidenceRecord ReadEvidence(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        ProjectId = reader.GetString(reader.GetOrdinal("project_id")),
        Kind = ParseEnum<EvidenceKind>(reader.GetString(reader.GetOrdinal("kind"))),
        Title = reader.GetString(reader.GetOrdinal("title")),
        Summary = reader.GetString(reader.GetOrdinal("summary")),
        SourceUri = reader.GetString(reader.GetOrdinal("source_uri")),
        SourceRef = Clean(reader.GetString(reader.GetOrdinal("source_ref"))),
        ContentHash = reader.GetString(reader.GetOrdinal("content_hash")),
        MetadataJson = reader.GetString(reader.GetOrdinal("metadata_json")),
        ObservedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("observed_at"))),
        IndexedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("indexed_at"))),
    };

    private static ProjectEventRecord ReadEvent(SqliteDataReader reader) => new()
    {
        Sequence = reader.GetInt64(reader.GetOrdinal("sequence")),
        StreamId = reader.GetString(reader.GetOrdinal("stream_id")),
        ProjectId = ReadNullableString(reader, "project_id"),
        Kind = reader.GetString(reader.GetOrdinal("kind")),
        Actor = reader.GetString(reader.GetOrdinal("actor")),
        PayloadJson = reader.GetString(reader.GetOrdinal("payload_json")),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))),
    };

    private static AgentRunRecord ReadAgentRun(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        ProjectId = reader.GetString(reader.GetOrdinal("project_id")),
        Operation = reader.GetString(reader.GetOrdinal("operation")),
        Provider = reader.GetString(reader.GetOrdinal("provider")),
        Model = reader.GetString(reader.GetOrdinal("model")),
        Prompt = reader.GetString(reader.GetOrdinal("prompt")),
        Response = reader.GetString(reader.GetOrdinal("response")),
        EvidenceIds = DeserializeReadOnlyList(reader.GetString(reader.GetOrdinal("evidence_ids_json"))),
        UsedFallback = reader.GetInt64(reader.GetOrdinal("used_fallback")) == 1,
        InputTokens = reader.GetInt32(reader.GetOrdinal("input_tokens")),
        OutputTokens = reader.GetInt32(reader.GetOrdinal("output_tokens")),
        StartedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("started_at"))),
        FinishedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("finished_at"))),
    };

    private static ProposalRecord ReadProposal(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        ProjectId = reader.GetString(reader.GetOrdinal("project_id")),
        Kind = ParseEnum<ProposalKind>(reader.GetString(reader.GetOrdinal("kind"))),
        Status = ParseEnum<ProposalStatus>(reader.GetString(reader.GetOrdinal("status"))),
        Title = reader.GetString(reader.GetOrdinal("title")),
        Summary = reader.GetString(reader.GetOrdinal("summary")),
        TargetPath = reader.GetString(reader.GetOrdinal("target_path")),
        BaseHash = reader.GetString(reader.GetOrdinal("base_hash")),
        BeforeContent = reader.GetString(reader.GetOrdinal("before_content")),
        AfterContent = reader.GetString(reader.GetOrdinal("after_content")),
        Diff = reader.GetString(reader.GetOrdinal("diff")),
        AgentRunId = ReadNullableString(reader, "agent_run_id"),
        CreatedBy = reader.GetString(reader.GetOrdinal("created_by")),
        CreatedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("created_at"))),
        ReviewedAt = ReadNullableDate(reader, "reviewed_at"),
        ReviewMessage = ReadNullableString(reader, "review_message"),
    };

    private static IndexRunRecord ReadIndexRun(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Trigger = reader.GetString(reader.GetOrdinal("trigger_name")),
        Status = reader.GetString(reader.GetOrdinal("status")),
        ProjectsSeen = reader.GetInt32(reader.GetOrdinal("projects_seen")),
        DocumentsSeen = reader.GetInt32(reader.GetOrdinal("documents_seen")),
        RepositoriesSeen = reader.GetInt32(reader.GetOrdinal("repositories_seen")),
        EvidenceChanged = reader.GetInt32(reader.GetOrdinal("evidence_changed")),
        Warnings = DeserializeReadOnlyList(reader.GetString(reader.GetOrdinal("warnings_json"))),
        StartedAt = ParseDateTime(reader.GetString(reader.GetOrdinal("started_at"))),
        FinishedAt = ReadNullableDate(reader, "finished_at"),
    };

    private static void AddProjectParameters(SqliteCommand command, ProjectRecord value)
    {
        Add(command, "$id", value.Id);
        Add(command, "$slug", value.Slug);
        Add(command, "$name", value.Name);
        Add(command, "$summary", value.Summary);
        Add(command, "$status", value.Status.ToString());
        Add(command, "$health", value.Health.ToString());
        Add(command, "$primarySource", value.PrimarySourcePath);
        Add(command, "$repositoryPath", value.RepositoryPath);
        Add(command, "$repositoryUrl", value.RepositoryUrl);
        Add(command, "$branch", value.Branch);
        Add(command, "$tags", Serialize(value.Tags));
        Add(command, "$createdAt", Format(value.CreatedAt));
        Add(command, "$updatedAt", Format(value.UpdatedAt));
        Add(command, "$lastActivityAt", value.LastActivityAt is null ? null : Format(value.LastActivityAt.Value));
    }

    private static void AddWorkItemParameters(SqliteCommand command, WorkItemRecord value)
    {
        Add(command, "$id", value.Id);
        Add(command, "$projectId", value.ProjectId);
        Add(command, "$parentId", value.ParentId);
        Add(command, "$kind", value.Kind.ToString());
        Add(command, "$title", value.Title);
        Add(command, "$description", value.Description);
        Add(command, "$status", value.Status.ToString());
        Add(command, "$priority", value.Priority);
        Add(command, "$progress", value.Progress);
        Add(command, "$dueAt", value.DueAt is null ? null : Format(value.DueAt.Value));
        Add(command, "$sourceUri", value.SourceUri);
        Add(command, "$sourceLine", value.SourceLine);
        Add(command, "$sourceKey", value.SourceKey);
        Add(command, "$origin", value.Origin);
        Add(command, "$createdAt", Format(value.CreatedAt));
        Add(command, "$updatedAt", Format(value.UpdatedAt));
    }

    private static void AddEvidenceParameters(SqliteCommand command, EvidenceRecord value)
    {
        Add(command, "$id", value.Id);
        Add(command, "$projectId", value.ProjectId);
        Add(command, "$kind", value.Kind.ToString());
        Add(command, "$title", value.Title);
        Add(command, "$summary", value.Summary);
        Add(command, "$sourceUri", value.SourceUri);
        Add(command, "$sourceRef", value.SourceRef ?? string.Empty);
        Add(command, "$contentHash", value.ContentHash);
        Add(command, "$metadataJson", value.MetadataJson);
        Add(command, "$observedAt", Format(value.ObservedAt));
        Add(command, "$indexedAt", Format(value.IndexedAt));
    }

    private static void AddProposalParameters(SqliteCommand command, ProposalRecord value)
    {
        Add(command, "$id", value.Id);
        Add(command, "$projectId", value.ProjectId);
        Add(command, "$kind", value.Kind.ToString());
        Add(command, "$status", value.Status.ToString());
        Add(command, "$title", value.Title);
        Add(command, "$summary", value.Summary);
        Add(command, "$targetPath", value.TargetPath);
        Add(command, "$baseHash", value.BaseHash);
        Add(command, "$beforeContent", value.BeforeContent);
        Add(command, "$afterContent", value.AfterContent);
        Add(command, "$diff", value.Diff);
        Add(command, "$agentRunId", value.AgentRunId);
        Add(command, "$createdBy", value.CreatedBy);
        Add(command, "$createdAt", Format(value.CreatedAt));
        Add(command, "$reviewedAt", value.ReviewedAt is null ? null : Format(value.ReviewedAt.Value));
        Add(command, "$reviewMessage", value.ReviewMessage);
    }

    private static void AddIndexRunParameters(SqliteCommand command, IndexRunRecord value)
    {
        Add(command, "$id", value.Id);
        Add(command, "$trigger", value.Trigger);
        Add(command, "$status", value.Status);
        Add(command, "$projectsSeen", value.ProjectsSeen);
        Add(command, "$documentsSeen", value.DocumentsSeen);
        Add(command, "$repositoriesSeen", value.RepositoriesSeen);
        Add(command, "$evidenceChanged", value.EvidenceChanged);
        Add(command, "$warnings", Serialize(value.Warnings));
        Add(command, "$startedAt", Format(value.StartedAt));
        Add(command, "$finishedAt", value.FinishedAt is null ? null : Format(value.FinishedAt.Value));
    }

    private static T ParseEnum<T>(string value) where T : struct, Enum =>
        Enum.TryParse(value, ignoreCase: true, out T result) ? result : default;

    public static string Slugify(string value)
    {
        string normalized = value.Normalize().ToLowerInvariant();
        Span<char> buffer = normalized.Length <= 512
            ? stackalloc char[normalized.Length]
            : new char[normalized.Length];
        int length = 0;
        bool dash = false;
        foreach (char character in normalized)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                buffer[length++] = character;
                dash = false;
            }
            else if (!dash && length > 0)
            {
                buffer[length++] = '-';
                dash = true;
            }
        }
        while (length > 0 && buffer[length - 1] == '-') length--;
        return length == 0 ? "project-" + Guid.NewGuid().ToString("N")[..8] : new string(buffer[..length]);
    }

    private static string? NormalizeOptionalPath(string? path)
    {
        string? expanded = EphemerisPaths.ExpandPath(path);
        return expanded is null ? null : Path.GetFullPath(expanded);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static IReadOnlyList<string> NormalizeTags(IEnumerable<string> tags) =>
        tags.Select(tag => tag.Trim().ToLowerInvariant())
            .Where(tag => tag.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Take(50)
            .ToArray();
}
