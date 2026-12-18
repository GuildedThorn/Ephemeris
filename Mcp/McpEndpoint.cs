using System.Text.Json;
using Ephemeris.Models;
using Ephemeris.Services;

namespace Ephemeris.Mcp;

public static class McpEndpoint
{
    private const string ProtocolVersion = "2025-06-18";

    public static void MapMcp(this WebApplication app)
    {
        app.MapPost("/mcp", HandleAsync).AllowAnonymous().RequireRateLimiting("local-api");
        app.MapGet("/mcp", () => Results.Json(new
        {
            name = "ephemeris",
            protocolVersion = ProtocolVersion,
            transport = "streamable-http",
            authentication = "Bearer token from the private integration descriptor",
        })).AllowAnonymous();
    }

    private static async Task<IResult> HandleAsync(
        HttpContext context,
        LocalApiTokenService token,
        ProjectIntelligenceService intelligence,
        ProjectQueryService queries,
        EphemerisStore store,
        ProposalService proposals,
        PulseService pulse,
        CancellationToken cancellationToken)
    {
        if (!token.Authorize(context.Request)) return Results.Unauthorized();
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(context.Request.Body,
                new JsonDocumentOptions { MaxDepth = 32 }, cancellationToken);
        }
        catch (JsonException exception)
        {
            return RpcError(null, -32700, "Parse error", exception.Message);
        }
        using (document)
        {
            JsonElement root = document.RootElement;
            JsonElement? id = root.TryGetProperty("id", out JsonElement idElement)
                ? idElement.Clone() : null;
            string method = root.TryGetProperty("method", out JsonElement methodElement)
                ? methodElement.GetString() ?? string.Empty : string.Empty;
            JsonElement parameters = root.TryGetProperty("params", out JsonElement paramsElement)
                ? paramsElement : default;

            if (id is null && method.StartsWith("notifications/", StringComparison.Ordinal))
                return Results.Accepted();

            try
            {
                return method switch
                {
                    "initialize" => RpcResult(id, new
                    {
                        protocolVersion = ProtocolVersion,
                        capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "ephemeris", version = "1.1.0" },
                        instructions = "Evidence-grounded project memory, Pulse execution, reconciliation, and proposal review.",
                    }),
                    "ping" => RpcResult(id, new { }),
                    "tools/list" => RpcResult(id, new { tools = Tools }),
                    "tools/call" => await CallToolAsync(
                        id, parameters, intelligence, queries, store, proposals, pulse, cancellationToken),
                    _ => RpcError(id, -32601, "Method not found", method),
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException)
            {
                return ToolError(id, exception.Message);
            }
            catch (Exception exception)
            {
                return RpcError(id, -32603, "Internal error", exception.GetBaseException().Message);
            }
        }
    }

    private static async Task<IResult> CallToolAsync(
        JsonElement? id,
        JsonElement parameters,
        ProjectIntelligenceService intelligence,
        ProjectQueryService queries,
        EphemerisStore store,
        ProposalService proposals,
        PulseService pulse,
        CancellationToken cancellationToken)
    {
        string name = parameters.TryGetProperty("name", out JsonElement nameElement)
            ? nameElement.GetString() ?? string.Empty : string.Empty;
        JsonElement arguments = parameters.TryGetProperty("arguments", out JsonElement argsElement)
            ? argsElement : default;
        string project = GetString(arguments, "project") ?? string.Empty;
        string instruction = GetString(arguments, "instruction") ?? string.Empty;
        object? structured;
        string text;

        switch (name)
        {
            case "project_list":
                DashboardSnapshot dashboard = await queries.DashboardAsync(cancellationToken);
                structured = dashboard.Projects;
                text = JsonSerializer.Serialize(structured, JsonIndented);
                break;
            case "project_graph":
                ProjectGraph? graph = await queries.GraphAsync(project, cancellationToken);
                if (graph is null) return ToolError(id, "Project not found.");
                structured = graph;
                text = JsonSerializer.Serialize(graph, JsonIndented);
                break;
            case "project_brief":
                return await IntelligenceTool(id,
                    intelligence.BriefAsync(project, instruction, "mcp", cancellationToken));
            case "project_plan":
                return await IntelligenceTool(id,
                    intelligence.PlanAsync(project, instruction, "mcp", createProposal: true, cancellationToken));
            case "project_reconcile":
                return await IntelligenceTool(id,
                    intelligence.ReconcileAsync(project, instruction, "mcp", createProposal: true, cancellationToken));
            case "project_next_actions":
                return await IntelligenceTool(id,
                    intelligence.NextActionsAsync(project, instruction, "mcp", cancellationToken));
            case "project_context_package":
                return await IntelligenceTool(id,
                    intelligence.ContextPackageAsync(project, instruction, "mcp", cancellationToken));
            case "decision_record":
                string? title = GetString(arguments, "title");
                string? rationale = GetString(arguments, "rationale");
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(rationale))
                    return ToolError(id, "title and rationale are required.");
                WorkItemRecord? decision = await intelligence.RecordDecisionAsync(
                    project, new DecisionRequest { Title = title, Rationale = rationale }, "mcp", cancellationToken);
                if (decision is null) return ToolError(id, "Project not found.");
                structured = decision;
                text = $"Decision recorded: {decision.Title}";
                break;
            case "pulse_status":
                PulseDashboardSnapshot pulseStatus = await pulse.DashboardAsync("mcp", cancellationToken);
                structured = pulseStatus;
                text = pulseStatus.ActiveSession is { } active
                    ? $"Active Pulse mission: {active.Session.Title} ({active.Session.Status})."
                    : "No active Pulse mission.";
                break;
            case "pulse_plan":
                PulsePlanRecord pulsePlan = await pulse.PlanAsync(new PulsePlanRequest
                {
                    AvailableMinutes = GetInt(arguments, "available_minutes", 90),
                    Energy = GetEnum(arguments, "energy", PulseEnergy.Medium),
                    Mode = GetEnum(arguments, "mode", PulseMode.Balanced),
                    Direction = GetString(arguments, "direction") ?? string.Empty,
                    Project = GetString(arguments, "project"),
                }, "mcp", cancellationToken);
                structured = pulsePlan;
                text = pulsePlan.Recommendations.Count == 0
                    ? "Pulse found no executable recommendation."
                    : JsonSerializer.Serialize(pulsePlan.Recommendations, JsonIndented);
                break;
            case "pulse_start":
                string? pulsePlanId = GetString(arguments, "plan_id");
                string? recommendationId = GetString(arguments, "recommendation_id");
                if (string.IsNullOrWhiteSpace(pulsePlanId) || string.IsNullOrWhiteSpace(recommendationId))
                    return ToolError(id, "plan_id and recommendation_id are required.");
                PulseSessionDetail started = await pulse.StartAsync(new PulseStartRequest
                {
                    PlanId = pulsePlanId,
                    RecommendationId = recommendationId,
                    Objective = GetString(arguments, "objective"),
                }, "mcp", cancellationToken);
                structured = started;
                text = started.Session.ContextMarkdown;
                break;
            case "pulse_log":
                string? logSessionId = GetString(arguments, "session_id");
                string? content = GetString(arguments, "content");
                if (string.IsNullOrWhiteSpace(logSessionId) || string.IsNullOrWhiteSpace(content))
                    return ToolError(id, "session_id and content are required.");
                PulseEntryRecord pulseEntry = await pulse.LogAsync(logSessionId, new PulseEntryRequest
                {
                    Kind = GetEnum(arguments, "kind", PulseEntryKind.Progress),
                    Content = content,
                    EvidenceUri = GetString(arguments, "evidence_uri"),
                    AffectTaskStatus = GetBool(arguments, "affect_task_status"),
                }, "mcp", cancellationToken);
                structured = pulseEntry;
                text = $"Pulse entry recorded: {pulseEntry.Kind}.";
                break;
            case "pulse_pause":
                string? pauseSessionId = GetString(arguments, "session_id");
                if (string.IsNullOrWhiteSpace(pauseSessionId)) return ToolError(id, "session_id is required.");
                PulseSessionDetail paused = await pulse.PauseAsync(pauseSessionId, "mcp", cancellationToken);
                structured = paused;
                text = "Pulse mission paused.";
                break;
            case "pulse_resume":
                string? resumeSessionId = GetString(arguments, "session_id");
                if (string.IsNullOrWhiteSpace(resumeSessionId)) return ToolError(id, "session_id is required.");
                PulseSessionDetail resumed = await pulse.ResumeAsync(resumeSessionId, "mcp", cancellationToken);
                structured = resumed;
                text = "Pulse mission resumed.";
                break;
            case "pulse_complete":
                string? completeSessionId = GetString(arguments, "session_id");
                string? summary = GetString(arguments, "summary");
                if (string.IsNullOrWhiteSpace(completeSessionId) || string.IsNullOrWhiteSpace(summary))
                    return ToolError(id, "session_id and summary are required.");
                PulseCompletionResult completed = await pulse.CompleteAsync(completeSessionId,
                    new PulseCompleteRequest
                    {
                        Outcome = GetEnum(arguments, "outcome", PulseOutcome.Partial),
                        Summary = summary,
                        ConfirmTaskComplete = GetBool(arguments, "confirm_task_complete"),
                        GenerateReconciliation = GetBool(arguments, "generate_reconciliation", true),
                        GenerateLogProposal = GetBool(arguments, "generate_log_proposal", true),
                    }, "mcp", cancellationToken);
                structured = completed;
                text = $"Pulse mission completed as {completed.Session.Session.Outcome}. "
                    + $"Reconcile proposal: {completed.Reconciliation?.Proposal?.Id ?? "none"}; "
                    + $"log proposal: {completed.LogProposal?.Id ?? "none"}.";
                break;
            case "pulse_abandon":
                string? abandonSessionId = GetString(arguments, "session_id");
                string? reason = GetString(arguments, "reason");
                if (string.IsNullOrWhiteSpace(abandonSessionId) || string.IsNullOrWhiteSpace(reason))
                    return ToolError(id, "session_id and reason are required.");
                PulseSessionDetail abandoned = await pulse.AbandonAsync(abandonSessionId,
                    new PulseAbandonRequest { Reason = reason }, "mcp", cancellationToken);
                structured = abandoned;
                text = "Pulse mission abandoned and retained in project history.";
                break;
            case "proposal_list":
                IReadOnlyList<ProposalRecord> proposalList = await store.ListProposalsAsync(
                    ProposalStatus.Pending, cancellationToken: cancellationToken);
                structured = proposalList;
                text = JsonSerializer.Serialize(proposalList, JsonIndented);
                break;
            case "proposal_accept":
                string? proposalId = GetString(arguments, "proposal_id");
                if (string.IsNullOrWhiteSpace(proposalId)) return ToolError(id, "proposal_id is required.");
                ProposalReviewResult review = await proposals.AcceptAsync(proposalId, "mcp", cancellationToken);
                structured = review;
                text = review.Message;
                if (!review.Success) return ToolError(id, review.Message, review);
                break;
            case "proposal_reject":
                string? rejectId = GetString(arguments, "proposal_id");
                if (string.IsNullOrWhiteSpace(rejectId)) return ToolError(id, "proposal_id is required.");
                ProposalReviewResult rejected = await proposals.RejectAsync(
                    rejectId, "mcp", GetString(arguments, "message"), cancellationToken);
                structured = rejected;
                text = rejected.Message;
                if (!rejected.Success) return ToolError(id, rejected.Message, rejected);
                break;
            default:
                return ToolError(id, $"Unknown tool: {name}");
        }
        return ToolResult(id, text, structured);
    }

    private static async Task<IResult> IntelligenceTool(
        JsonElement? id,
        Task<IntelligenceResult?> operation)
    {
        IntelligenceResult? result = await operation;
        return result is null
            ? ToolError(id, "Project not found.")
            : ToolResult(id, result.Markdown, result);
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
            ? value.GetString() : null;

    private static int GetInt(JsonElement element, string property, int fallback) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.TryGetInt32(out int result) ? result : fallback;

    private static bool GetBool(JsonElement element, string property, bool fallback = false) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;

    private static T GetEnum<T>(JsonElement element, string property, T fallback)
        where T : struct, Enum
    {
        string? value = GetString(element, property);
        return value is not null && Enum.TryParse(value, ignoreCase: true, out T result)
            ? result : fallback;
    }

    private static IResult ToolResult(JsonElement? id, string text, object? structured) =>
        RpcResult(id, new
        {
            content = new[] { new { type = "text", text } },
            structuredContent = structured,
            isError = false,
        });

    private static IResult ToolError(JsonElement? id, string text, object? structured = null) =>
        RpcResult(id, new
        {
            content = new[] { new { type = "text", text } },
            structuredContent = structured,
            isError = true,
        });

    private static IResult RpcResult(JsonElement? id, object result) => Results.Json(new
    {
        jsonrpc = "2.0",
        id,
        result,
    });

    private static IResult RpcError(JsonElement? id, int code, string message, string? data = null) =>
        Results.Json(new
        {
            jsonrpc = "2.0",
            id,
            error = new { code, message, data },
        });

    private static readonly JsonSerializerOptions JsonIndented = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private static readonly object[] Tools =
    [
        Tool("project_list", "List project summaries, health, progress, and next actions.", new { type = "object", properties = new { } }),
        Tool("project_graph", "Read a project's typed graph and evidence.", ProjectSchema()),
        Tool("project_brief", "Generate an evidence-cited executive project brief.", InstructionSchema()),
        Tool("project_plan", "Generate an evidence-cited plan and a reviewable Markdown proposal.", InstructionSchema()),
        Tool("project_reconcile", "Compare project documentation with repository/test evidence and propose corrections.", InstructionSchema()),
        Tool("project_next_actions", "Rank the project's highest-leverage next actions.", InstructionSchema()),
        Tool("project_context_package", "Build a self-contained, cited coding-agent handoff.", InstructionSchema()),
        Tool("pulse_status", "Read the active Pulse mission, today's focus totals, streak, and recent sessions.", EmptySchema()),
        Tool("pulse_plan", "Rank evidence-backed work for a bounded time and energy window.", PulsePlanSchema()),
        Tool("pulse_start", "Start one recommendation and receive its copy-ready agent context package.", new
        {
            type = "object",
            properties = new
            {
                plan_id = new { type = "string" },
                recommendation_id = new { type = "string" },
                objective = new { type = "string" },
            },
            required = new[] { "plan_id", "recommendation_id" },
        }),
        Tool("pulse_log", "Append progress, evidence, blockers, notes, or decisions to an active mission.", PulseLogSchema()),
        Tool("pulse_pause", "Pause an active Pulse mission without losing its context.", SessionSchema()),
        Tool("pulse_resume", "Resume a paused Pulse mission.", SessionSchema()),
        Tool("pulse_complete", "Close a Pulse mission, reconcile evidence, and propose its Markdown flight log.", PulseCompleteSchema()),
        Tool("pulse_abandon", "Abandon a Pulse mission while retaining its execution history.", new
        {
            type = "object",
            properties = new
            {
                session_id = new { type = "string" },
                reason = new { type = "string" },
            },
            required = new[] { "session_id", "reason" },
        }),
        Tool("decision_record", "Record a durable project decision with rationale.", new
        {
            type = "object",
            properties = new
            {
                project = new { type = "string", description = "Project ID or slug." },
                title = new { type = "string" },
                rationale = new { type = "string" },
            },
            required = new[] { "project", "title", "rationale" },
        }),
        Tool("proposal_list", "List pending Markdown write-back proposals.", new { type = "object", properties = new { } }),
        Tool("proposal_accept", "Accept a proposal after stale-file and path-containment checks.", ProposalSchema()),
        Tool("proposal_reject", "Reject a pending proposal.", ProposalSchema()),
    ];

    private static object Tool(string name, string description, object inputSchema) =>
        new { name, description, inputSchema };

    private static object EmptySchema() => new { type = "object", properties = new { } };

    private static object ProjectSchema() => new
    {
        type = "object",
        properties = new { project = new { type = "string", description = "Project ID or slug." } },
        required = new[] { "project" },
    };

    private static object InstructionSchema() => new
    {
        type = "object",
        properties = new
        {
            project = new { type = "string", description = "Project ID or slug." },
            instruction = new { type = "string", description = "Optional focus or constraint." },
        },
        required = new[] { "project" },
    };

    private static object ProposalSchema() => new
    {
        type = "object",
        properties = new
        {
            proposal_id = new { type = "string" },
            message = new { type = "string" },
        },
        required = new[] { "proposal_id" },
    };

    private static object SessionSchema() => new
    {
        type = "object",
        properties = new { session_id = new { type = "string" } },
        required = new[] { "session_id" },
    };

    private static object PulsePlanSchema() => new
    {
        type = "object",
        properties = new
        {
            available_minutes = new { type = "integer", minimum = 15, maximum = 720, @default = 90 },
            energy = new { type = "string", @enum = new[] { "low", "medium", "high" } },
            mode = new { type = "string", @enum = new[] { "balanced", "quickWins", "deepWork", "unblock", "ship" } },
            direction = new { type = "string" },
            project = new { type = "string", description = "Optional project ID or slug." },
        },
    };

    private static object PulseLogSchema() => new
    {
        type = "object",
        properties = new
        {
            session_id = new { type = "string" },
            kind = new { type = "string", @enum = new[] { "note", "progress", "evidence", "blocker", "decision" } },
            content = new { type = "string" },
            evidence_uri = new { type = "string" },
            affect_task_status = new { type = "boolean", @default = false },
        },
        required = new[] { "session_id", "content" },
    };

    private static object PulseCompleteSchema() => new
    {
        type = "object",
        properties = new
        {
            session_id = new { type = "string" },
            outcome = new { type = "string", @enum = new[] { "completed", "partial", "blocked", "pivoted" } },
            summary = new { type = "string" },
            confirm_task_complete = new { type = "boolean", @default = false },
            generate_reconciliation = new { type = "boolean", @default = true },
            generate_log_proposal = new { type = "boolean", @default = true },
        },
        required = new[] { "session_id", "summary" },
    };
}
