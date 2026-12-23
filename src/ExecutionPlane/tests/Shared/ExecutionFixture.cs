using Npgsql;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Execution.Tests.Infrastructure;

public sealed partial class ExecutionFixture : IAsyncLifetime
{
    private readonly string _root = LocateRoot();
    private readonly string _configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _db = null!;
    internal NpgsqlDataSource Admin => _admin;
    internal TestTenant Tenant { get; private set; } = null!;
    internal TestDefinitions Definitions => new(_root);
    internal Guid Sequential
    {
        get; private set;
    }
    internal Guid Reviewer
    {
        get; private set;
    }
    internal Guid Parallel
    {
        get; private set;
    }
    internal Guid Approval
    {
        get; private set;
    }
    internal Guid ApprovalTimeout
    {
        get; private set;
    }

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("WION_TEST_E2E") != "true")
            throw new InvalidOperationException("Explicit E2E opt-in required.");
        _admin = NpgsqlDataSource.Create(Required("WION_TEST_ADMIN_CONNECTION"));
        _db = NpgsqlDataSource.Create(Required("WION_TEST_CONNECTION"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await VerifyOrMigrateAsync(timeout.Token);

        Tenant = await NewTenantAsync(timeout.Token);
        Sequential = await PublishAsync(Tenant, Definitions.Read("refund-dynamic"), timeout.Token);
        Reviewer = await PublishAsync(Tenant, Definitions.Read("refund-dynamic-v2"), timeout.Token);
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
        await StartConnectorAsync(timeout.Token);
        foreach (var worker in DedicatedWorkers)
        {
            Start(worker);
        }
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

    public async Task DisposeAsync()
    {
        foreach (var pool in _workers.Keys.ToArray())
            await StopAsync(pool);
        await StopConnectorAsync();
        Tenant?.Dispose();
        if (_db is not null)
            await _db.DisposeAsync();
        if (_admin is not null)
            await _admin.DisposeAsync();
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name)
        ?? throw new InvalidOperationException($"Set {name} to isolated test infrastructure.");

    private static string LocateRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "WionAgent.sln")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Solution root not found.");
    }
}
