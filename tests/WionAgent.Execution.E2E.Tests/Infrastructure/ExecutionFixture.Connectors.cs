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
    private string? _connectorDatabase;
    private NpgsqlDataSource? _connectorAdmin;
    internal string RegistryMcpEndpoint => _connectorOrigin + "/mcp";
    internal const string TaskConnectorToken = "synthetic-connector-test-only-token";
    internal Guid HttpLookup { get; private set; }
    internal Guid McpLookup { get; private set; }
    internal Guid Mutation { get; private set; }

    private async Task StartConnectorAsync(CancellationToken ct)
    {
        // The connector's business effects belong in a separate disposable database.
        var database = "wion_e2e_connector_" + Guid.NewGuid().ToString("N");
        await using (var connection = await _admin.OpenConnectionAsync(ct))
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database}", connection))
            await create.ExecuteNonQueryAsync(ct);
        _connectorDatabase = database;
        var admin = new NpgsqlConnectionStringBuilder(Required("WION_TEST_ADMIN_CONNECTION")) { Database = database };
        _connectorAdmin = NpgsqlDataSource.Create(admin.ConnectionString);
        await using (var connection = await _connectorAdmin.OpenConnectionAsync(ct))
        await using (var setup = new NpgsqlCommand(await File.ReadAllTextAsync(
            Path.Combine(_root, "examples/OrderConnector.Api/task-demo.sql"), ct), connection))
            await setup.ExecuteNonQueryAsync(ct);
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
            ["WION_DEMO_TASK_DB"] = new NpgsqlConnectionStringBuilder(Required("WION_TEST_CONNECTION"))
                { Database = database }.ConnectionString
        });
        _connectorClient = new HttpClient { BaseAddress = new Uri(_connectorOrigin), Timeout = TimeSpan.FromSeconds(3) };
        await EventuallyAsync(async () =>
        {
            try { using var response = await _connectorClient.GetAsync("/healthz"); return response.IsSuccessStatusCode ? "ready" : null; }
            catch (HttpRequestException) { return null; }
        }, 15);
    }

    private async Task StopConnectorAsync()
    {
        if (_connector is not null) await _connector.DisposeAsync();
        _connectorClient?.Dispose();
        if (_connectorAdmin is not null) await _connectorAdmin.DisposeAsync();
        if (_connectorDatabase is { } database)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var connection = await _admin.OpenConnectionAsync(deadline.Token);
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database}", connection);
            await drop.ExecuteNonQueryAsync(deadline.Token);
        }
    }

    internal async Task<(long Records, long Receives)> TaskReviewStatsAsync(string order)
    {
        await using var connection = await _connectorAdmin!.OpenConnectionAsync();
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
