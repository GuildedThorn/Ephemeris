using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Ephemeris.Tests.Integration;

[Collection("auth-api")]
public sealed class ProjectApiTests(AuthApiFixture fixture)
{
    [Fact]
    public async Task PulseRanksLaunchesLogsReconcilesAndProposesFlightLog()
    {
        using HttpClient client = fixture.NewClient();
        string username = "pulse_" + Guid.NewGuid().ToString("N")[..8];
        const string password = "pulse-mission-123";
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(
            "/api/auth/register", new { username, password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(
            "/api/auth/login", new { username, password })).StatusCode);

        string projectFile = Path.Combine(fixture.VaultPath, "07 Projects",
            "Pulse Engine " + Guid.NewGuid().ToString("N")[..6] + ".md");
        await File.WriteAllTextAsync(projectFile,
            "# Pulse Engine\n\nShip one evidence-backed execution loop.\n");
        JsonElement created = await (await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Pulse Engine " + Guid.NewGuid().ToString("N")[..6],
            summary = "Select and finish a bounded launch slice.",
            primarySourcePath = projectFile,
        })).Content.ReadFromJsonAsync<JsonElement>();
        string projectId = created.GetProperty("id").GetString()!;
        string projectSlug = created.GetProperty("slug").GetString()!;

        JsonElement launchTask = await (await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/work-items", new
            {
                kind = "task",
                title = "Implement the launch slice",
                description = "Effort: 45m. Wire the launch path. Definition of done: the integration test passes.",
                status = "ready",
                priority = 4,
            })).Content.ReadFromJsonAsync<JsonElement>();
        string taskId = launchTask.GetProperty("id").GetString()!;
        _ = await client.PostAsJsonAsync($"/api/projects/{projectId}/work-items", new
        {
            kind = "task",
            title = "Document optional polish",
            description = "Effort: 30m.",
            status = "planned",
            priority = 1,
        });

        HttpResponseMessage planResponse = await client.PostAsJsonAsync("/api/pulse/plan", new
        {
            availableMinutes = 60,
            energy = "high",
            mode = "ship",
            project = projectSlug,
            direction = "Ship the launch slice tonight.",
        });
        Assert.Equal(HttpStatusCode.OK, planResponse.StatusCode);
        JsonElement plan = await planResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(plan.GetProperty("candidateCount").GetInt32() >= 2);
        JsonElement recommendation = plan.GetProperty("recommendations")[0];
        Assert.Equal(taskId, recommendation.GetProperty("workItemId").GetString());
        Assert.Equal(45, recommendation.GetProperty("estimateMinutes").GetInt32());
        Assert.True(recommendation.GetProperty("score").GetInt32() > 50);
        Assert.NotEmpty(recommendation.GetProperty("citations").EnumerateArray());

        HttpResponseMessage startResponse = await client.PostAsJsonAsync("/api/pulse/sessions", new
        {
            planId = plan.GetProperty("id").GetString(),
            recommendationId = recommendation.GetProperty("id").GetString(),
        });
        Assert.Equal(HttpStatusCode.Created, startResponse.StatusCode);
        JsonElement started = await startResponse.Content.ReadFromJsonAsync<JsonElement>();
        string sessionId = started.GetProperty("session").GetProperty("id").GetString()!;
        Assert.Equal("active", started.GetProperty("session").GetProperty("status").GetString());
        Assert.Contains("agent context package", started.GetProperty("session").GetProperty("contextMarkdown").GetString(),
            StringComparison.OrdinalIgnoreCase);

        JsonElement activeDashboard = await client.GetFromJsonAsync<JsonElement>("/api/pulse");
        Assert.Equal(sessionId, activeDashboard.GetProperty("activeSession")
            .GetProperty("session").GetProperty("id").GetString());

        using JsonDocument descriptor = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(fixture.DataPath, "integration.json")));
        string token = descriptor.RootElement.GetProperty("token").GetString()!;
        using (var mcpRequest = new HttpRequestMessage(HttpMethod.Post, "/mcp"))
        {
            mcpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            mcpRequest.Content = new StringContent(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 11,
                method = "tools/call",
                @params = new
                {
                    name = "pulse_log",
                    arguments = new
                    {
                        session_id = sessionId,
                        kind = "progress",
                        content = "Coding agent attached to the browser-launched mission.",
                    },
                },
            }), Encoding.UTF8, "application/json");
            HttpResponseMessage mcpLog = await client.SendAsync(mcpRequest);
            Assert.Equal(HttpStatusCode.OK, mcpLog.StatusCode);
            Assert.Contains("Pulse entry recorded", await mcpLog.Content.ReadAsStringAsync());
        }

        JsonElement paused = await (await client.PostAsync(
            $"/api/pulse/sessions/{sessionId}/pause", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("paused", paused.GetProperty("session").GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, paused.GetProperty("session").GetProperty("pausedAt").ValueKind);
        JsonElement resumed = await (await client.PostAsync(
            $"/api/pulse/sessions/{sessionId}/resume", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("active", resumed.GetProperty("session").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, resumed.GetProperty("session").GetProperty("pausedAt").ValueKind);

        HttpResponseMessage logResponse = await client.PostAsJsonAsync(
            $"/api/pulse/sessions/{sessionId}/entries", new
            {
                kind = "evidence",
                content = "The integration test now passes.",
                evidenceUri = "test://pulse/integration",
            });
        Assert.Equal(HttpStatusCode.OK, logResponse.StatusCode);

        HttpResponseMessage completeResponse = await client.PostAsJsonAsync(
            $"/api/pulse/sessions/{sessionId}/complete", new
            {
                outcome = "completed",
                summary = "Implemented and verified the bounded launch slice.",
                confirmTaskComplete = true,
                generateReconciliation = true,
                generateLogProposal = true,
            });
        Assert.Equal(HttpStatusCode.OK, completeResponse.StatusCode);
        JsonElement completion = await completeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("completed", completion.GetProperty("session")
            .GetProperty("session").GetProperty("status").GetString());
        Assert.Equal("reconcile", completion.GetProperty("reconciliation")
            .GetProperty("operation").GetString());
        JsonElement logProposal = completion.GetProperty("logProposal");
        Assert.Equal("pulseLog", logProposal.GetProperty("kind").GetString());
        Assert.Contains("Pulse Log", logProposal.GetProperty("afterContent").GetString());

        JsonElement updatedTask = await client.GetFromJsonAsync<JsonElement>($"/api/work-items/{taskId}");
        Assert.Equal("done", updatedTask.GetProperty("status").GetString());
        Assert.Equal(100, updatedTask.GetProperty("progress").GetInt32());

        string logProposalId = logProposal.GetProperty("id").GetString()!;
        HttpResponseMessage accepted = await client.PostAsync(
            $"/api/proposals/{logProposalId}/accept", null);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        string pulseLogPath = Path.Combine(Path.GetDirectoryName(projectFile)!,
            created.GetProperty("name").GetString() + " - Pulse Log.md");
        Assert.Contains("Implemented and verified", await File.ReadAllTextAsync(pulseLogPath));

        JsonElement closedDashboard = await client.GetFromJsonAsync<JsonElement>("/api/pulse");
        Assert.Equal(JsonValueKind.Null, closedDashboard.GetProperty("activeSession").ValueKind);
        Assert.True(closedDashboard.GetProperty("completedToday").GetInt32() >= 1);
    }

    [Fact]
    public async Task ProjectGraphPlanProposalAndMcpRoundTrip()
    {
        using HttpClient client = fixture.NewClient();
        string username = "planner_" + Guid.NewGuid().ToString("N")[..8];
        const string password = "project-memory-123";
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(
            "/api/auth/register", new { username, password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(
            "/api/auth/login", new { username, password })).StatusCode);

        string projectFile = Path.Combine(fixture.VaultPath, "07 Projects", "Test Voyage.md");
        await File.WriteAllTextAsync(projectFile, "# Test Voyage\n\nA durable test project.\n");
        JsonElement created = await (await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Test Voyage",
            summary = "Prove the project-memory loop.",
            primarySourcePath = projectFile,
            tags = new[] { "test", "ephemeris" },
        })).Content.ReadFromJsonAsync<JsonElement>();
        string projectId = created.GetProperty("id").GetString()!;

        HttpResponseMessage taskResponse = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/work-items", new
            {
                kind = "task",
                title = "Close the evidence loop",
                status = "inProgress",
                priority = 4,
                progress = 40,
            });
        Assert.Equal(HttpStatusCode.Created, taskResponse.StatusCode);

        JsonElement graph = await client.GetFromJsonAsync<JsonElement>(
            $"/api/projects/{projectId}/graph");
        Assert.Equal("Test Voyage", graph.GetProperty("project").GetProperty("name").GetString());
        Assert.Contains(graph.GetProperty("nodes").EnumerateArray(),
            node => node.GetProperty("title").GetString() == "Close the evidence loop");

        JsonElement plan = await (await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/intelligence/plan",
            new { instruction = "Make the next milestone explicit.", createProposal = true }))
            .Content.ReadFromJsonAsync<JsonElement>();
        JsonElement proposal = plan.GetProperty("proposal");
        string proposalId = proposal.GetProperty("id").GetString()!;
        Assert.Contains("ephemeris:plan:start", proposal.GetProperty("afterContent").GetString());

        HttpResponseMessage accepted = await client.PostAsync(
            $"/api/proposals/{proposalId}/accept", null);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Contains("ephemeris:plan:start", await File.ReadAllTextAsync(projectFile));

        using JsonDocument descriptor = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(fixture.DataPath, "integration.json")));
        string token = descriptor.RootElement.GetProperty("token").GetString()!;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""",
            Encoding.UTF8, "application/json");
        HttpResponseMessage mcp = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, mcp.StatusCode);
        string mcpJson = await mcp.Content.ReadAsStringAsync();
        Assert.Contains("project_reconcile", mcpJson);
        Assert.Contains("pulse_complete", mcpJson);
        Assert.DoesNotContain(token, mcpJson);
    }

    [Fact]
    public async Task McpRejectsMissingIntegrationToken()
    {
        using HttpClient client = fixture.NewClient();
        HttpResponseMessage response = await client.PostAsync("/mcp",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
