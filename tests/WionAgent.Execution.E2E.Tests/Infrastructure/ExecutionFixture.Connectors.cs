using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Npgsql;
using Temporalio.Client;
using Temporalio.Api.Enums.V1;
using Temporalio.Common;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    private WorkerProcess? _connector;
    private HttpClient? _connectorClient;
    private string? _connectorOrigin;
    internal string RegistryMcpEndpoint => _connectorOrigin + "/mcp";
    internal const string TaskConnectorToken = "synthetic-connector-test-only-token";
    internal Guid HttpLookup { get; private set; }
    internal Guid McpLookup { get; private set; }
    internal Guid Mutation { get; private set; }

    private async Task StartConnectorAsync()
    {
        await using (var connection = await _admin.OpenConnectionAsync())
        await using (var setup = new NpgsqlCommand(await File.ReadAllTextAsync(
            Path.Combine(_root, "examples/OrderConnector.Api/task-demo.sql")), connection))
            await setup.ExecuteNonQueryAsync();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        _connectorOrigin = $"http://127.0.0.1:{port}";
        var dll = Path.Combine(_root, "examples", "OrderConnector.Api", "bin", _configuration, "net10.0",
            "WionAgent.Examples.OrderConnector.Api.dll");
        _connector = new WorkerProcess(_root, dll, new Dictionary<string, string>
        {
            ["ASPNETCORE_URLS"] = _connectorOrigin,
            ["WION_DEMO_TASK_TOKEN"] = TaskConnectorToken,
            ["WION_DEMO_TASK_DB"] = Required("WION_TEST_CONNECTION")
        });
        _connectorClient = new HttpClient { BaseAddress = new Uri(_connectorOrigin), Timeout = TimeSpan.FromSeconds(3) };
        await EventuallyAsync(async () =>
        {
            try { using var response = await _connectorClient.GetAsync("/healthz"); return response.IsSuccessStatusCode ? "ready" : null; }
            catch (HttpRequestException) { return null; }
        }, 15);
    }

    internal async Task<(long Records, long Receives)> TaskReviewStatsAsync(string order)
    {
        await using var connection = await _admin.OpenConnectionAsync();
        await using var query = new NpgsqlCommand("""
            SELECT count(*),coalesce(sum(receives),0) FROM synthetic_connector.reviews
            WHERE org=@org AND project=@project AND order_id=@order
            """, connection);
        query.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        query.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        query.Parameters.AddWithValue("order", order);
        await using var row = await query.ExecuteReaderAsync();
        await row.ReadAsync();
        return (row.GetInt64(0), row.GetInt64(1));
    }

    internal async Task<(int Calls, int Records)> MutationStatsAsync(string order)
    {
        var stats = await _connectorClient!.GetFromJsonAsync<JsonElement>("/stats/" + order);
        return (stats.GetProperty("calls").GetInt32(), stats.GetProperty("records").GetInt32());
    }

    internal async Task<string?> ToolStateAsync(Guid run, string node)
    {
        await using var c = await _admin.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT state FROM execution.tool_calls WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
            """, c);
        cmd.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        cmd.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        cmd.Parameters.AddWithValue("run", run);
        cmd.Parameters.AddWithValue("node", node);
        return (string?)await cmd.ExecuteScalarAsync();
    }

    internal async Task<WorkflowHistory> EngineHistoryAsync(Guid run)
    {
        var client = await TemporalClient.ConnectAsync(new(Required("WION_TEST_TEMPORAL_ADDRESS"))
        { Namespace = Environment.GetEnvironmentVariable("WION_TEST_TEMPORAL_NAMESPACE") ?? "default" });
        return await client.GetWorkflowHandle(DefaultExecutionProfile.WorkflowId(Tenant.Scope, run)).FetchHistoryAsync();
    }

    internal async Task<EventType[]> EngineEventsAsync(Guid run) =>
        (await EngineHistoryAsync(run)).Events.Select(e => e.EventType).ToArray();

    internal async Task WakeWithoutDecisionAsync(Guid run, string node)
    {
        var client = await TemporalClient.ConnectAsync(new(Required("WION_TEST_TEMPORAL_ADDRESS"))
        { Namespace = Environment.GetEnvironmentVariable("WION_TEST_TEMPORAL_NAMESPACE") ?? "default" });
        var handle = client.GetWorkflowHandle(DefaultExecutionProfile.WorkflowId(Tenant.Scope, run));
        await handle.SignalAsync(DynamicExecution.ApprovalSignal, [new ApprovalNotice(node, Guid.NewGuid())]);
    }
}
