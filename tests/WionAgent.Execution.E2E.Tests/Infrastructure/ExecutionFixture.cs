using Npgsql;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture : IAsyncLifetime
{
    private static readonly string[] DedicatedWorkers = ["Workflow", "Activity", "Tool", "Agent", "DurableDispatch"];
    private readonly Dictionary<string, WorkerProcess> _workers = new(StringComparer.Ordinal);
    private readonly string _root = LocateRoot();
    private readonly string _configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _db = null!;
    internal TestTenant Tenant { get; private set; } = null!;
    internal TestDefinitions Definitions => new(_root);
    internal Guid Sequential { get; private set; }
    internal Guid Tool { get; private set; }
    internal Guid Parallel { get; private set; }
    internal Guid Approval { get; private set; }
    internal Guid ApprovalTimeout { get; private set; }

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("WION_TEST_E2E") != "true")
            throw new InvalidOperationException("Explicit E2E opt-in required.");
        _admin = NpgsqlDataSource.Create(Required("WION_TEST_ADMIN_CONNECTION"));
        _db = NpgsqlDataSource.Create(Required("WION_TEST_CONNECTION"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        if (Environment.GetEnvironmentVariable("WION_TEST_INITIALIZE") == "true")
        {
            // Never initialize a nonempty execution schema. Disposable database only.
            await using var c = await _admin.OpenConnectionAsync(timeout.Token);
            await using (var check = new NpgsqlCommand("SELECT to_regnamespace('execution') IS NULL", c))
                if ((bool)(await check.ExecuteScalarAsync(timeout.Token))! != true)
                    throw new InvalidOperationException("WION_TEST_INITIALIZE expects an empty execution schema.");
            foreach (var file in Directory.GetFiles(Path.Combine(_root, "deploy/postgres"), "*.sql").Order(StringComparer.Ordinal))
            {
                await using var cmd = new NpgsqlCommand(await File.ReadAllTextAsync(file, timeout.Token), c);
                await cmd.ExecuteNonQueryAsync(timeout.Token);
            }
        }

        Tenant = await NewTenantAsync(timeout.Token);
        Sequential = await PublishAsync(Tenant, Definitions.Read("refund-dynamic"), timeout.Token);
        Tool = await PublishAsync(Tenant, Definitions.Read("refund-dynamic-v2"), timeout.Token);
        Parallel = await PublishAsync(Tenant, Definitions.Read("refund-parallel"), timeout.Token);
        var approval = Definitions.Read("refund-parallel-approval");
        Approval = await PublishAsync(Tenant, approval, timeout.Token);
        ApprovalTimeout = await PublishAsync(Tenant, approval with
        {
            Name = "refund-approval-expiry-test",
            Nodes = approval.Nodes.Select(n => n.Type == "approval" ? n with { ApprovalTimeoutSeconds = 3 } : n).ToArray()
        }, timeout.Token);
        HttpLookup = await PublishAsync(Tenant, Definitions.Read("order-http-lookup"), timeout.Token);
        McpLookup = await PublishAsync(Tenant, Definitions.Read("order-mcp-lookup"), timeout.Token);
        Mutation = await PublishAsync(Tenant, Definitions.Read("order-approval-mutation"), timeout.Token);
        Collaboration = await PublishAsync(Tenant, Definitions.Read("order-agent-collaboration"), timeout.Token);
        McpCollaboration = await PublishAsync(Tenant, Definitions.Read("order-agent-mcp-collaboration"), timeout.Token);
        Function = await PublishAsync(Tenant, Definitions.Read("order-agent-function"), timeout.Token);
        Conversation = await PublishAsync(Tenant, Definitions.Read("order-agent-conversation"), timeout.Token);
        await StartConnectorAsync();
        foreach (var pool in DedicatedWorkers) Start(pool);
    }

    internal async Task<TestTenant> NewTenantAsync(CancellationToken ct = default)
    {
        var tenant = new TestTenant(_db);
        try
        {
            await DemoPublisher.SetupAsync(_admin, tenant.Scope, tenant.Tokens, 100, 50, ct);
            return tenant;
        }
        catch { tenant.Dispose(); throw; }
    }

    internal Task<Guid> PublishAsync(TestTenant tenant, WorkflowDefinition definition, CancellationToken ct = default) =>
        new DefinitionPublisher(_admin).PublishAsync(tenant.Scope, definition, Definitions.Capabilities(), "mock", ct);

    internal void Start(string pool, string? fault = null, bool mutations = true, int? probePort = null,
        int? taskProjectSlots = null, bool enableTasks = false, bool legacyOrderModule = true)
    {
        if (_workers.ContainsKey(pool)) throw new InvalidOperationException("Worker already running.");
        var host = pool == "DurableDispatchReplica" ? "DurableDispatch" : pool;
        var key = host == "DurableDispatch" ? "dispatch" : host.ToLowerInvariant();
        var task = host is "Task" or "Workflow" or "Activity" or "Tool";
        var env = new Dictionary<string, string>
        {
            ["WION_CONNECTION"] = Required("WION_TEST_CONNECTION"),
            ["WION_WORKER_MODE"] = "dedicated",
            ["WION_ORG_ID"] = Tenant.Scope.OrganizationId.ToString(),
            ["WION_PROJECT_ID"] = Tenant.Scope.ProjectId.ToString(),
            ["WION_ARTIFACT_KEY_ID"] = "e2e",
            ["WION_ARTIFACT_KEY_BASE64"] = Convert.ToBase64String(Tenant.Key),
            ["TEMPORAL_ADDRESS"] = Required("WION_TEST_TEMPORAL_ADDRESS"),
            ["TEMPORAL_NAMESPACE"] = Environment.GetEnvironmentVariable("WION_TEST_TEMPORAL_NAMESPACE") ?? "default"
        };
        var logicalPools = host == "Task" ? new[] { "workflow", "activity", "tool" } : [key];
        foreach (var logicalPool in logicalPools)
            env["WION_" + logicalPool.ToUpperInvariant() + "_TOKEN"] = Tenant.Tokens[logicalPool];
        if (task) env["WION_TASK_POOLS"] = string.Join(",", logicalPools);
        if (task && !legacyOrderModule) env["WION_ENABLE_LEGACY_ORDER_MODULE"] = "false";
        if (probePort is { } port) env["WION_WORKER_PROBE_PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (taskProjectSlots is { } slots) env["WION_TASK_PROJECT_SLOTS"] = slots.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (enableTasks)
        {
            env["WION_ENABLE_DECLARATIVE_TASKS"] = "true";
            env["WION_TASK_ALLOW_LOCAL_HTTP"] = "true";
            env["WION_TASK_HTTP_ORIGINS"] = _connectorOrigin!;
            env["WION_CREDENTIAL_KEY_BASE64"] = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Tenant.Key));
            env["WION_CREDENTIAL_KEY_ID"] = "test-provider";
        }
        if (pool is "Task" or "Tool" or "Agent")
        {
            env["WION_CONNECTOR_BASE_URL"] = _connectorOrigin!;
            env["WION_ALLOW_LOCAL_HTTP"] = "true";
            env["WION_ENABLE_MUTATIONS"] = mutations ? "true" : "false";
        }
        var application = task ? "Execution.Task" : host == "Agent" ? "Execution.Agent" : host;
        _workers.Add(pool, new WorkerProcess(_root, application, _configuration, env, fault));
    }

    internal async Task StopAsync(string pool)
    {
        if (_workers.Remove(pool, out var worker)) await worker.DisposeAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var pool in _workers.Keys.ToArray()) await StopAsync(pool);
        if (_connector is not null) await _connector.DisposeAsync();
        _connectorClient?.Dispose();
        Tenant?.Dispose();
        if (_db is not null) await _db.DisposeAsync();
        if (_admin is not null) await _admin.DisposeAsync();
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name)
        ?? throw new InvalidOperationException($"Set {name} to isolated test infrastructure.");

    private static string LocateRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "WionAgent.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Solution root not found.");
    }
}
