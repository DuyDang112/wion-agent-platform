using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;
using WionAgent.Runtime.Tools;

namespace WionAgent.Execution.Tests.Infrastructure;

internal static class HttpGatewayActivity
{
    internal const string Origin = "https://connector.example.invalid";

    internal static async Task<WorkflowStart> AdmitAsync(HttpTaskFixture published)
    {
        var result = await published.Tenant.Runs.AdmitDynamicAsync(
            Guid.NewGuid(), published.Deployment, 0, HttpTaskFixture.Input, default);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    internal static async Task<(BoundActivity Work, PreparedTask Task)> PrepareAsync(
        TestTenant tenant,
        WorkflowStart start,
        string engine,
        int attempt = 1)
    {
        var work = new BoundActivity(tenant, start, engine, "lookup", "task", attempt);
        await work.BindAsync();
        var step = await work.Preparation.PrepareAsync(work.Request, work.Scope, default);
        Assert.True(step.IsSuccess, step.Error?.Code);
        Assert.True(step.Value.Task?.IsSuccess, step.Value.Task?.Error?.Code);
        return (work, step.Value.Task!.Value);
    }

    internal static async Task<Result<ToolResult>> InvokeAsync(
        TestTenant tenant,
        BoundActivity work,
        PreparedTask prepared,
        ConnectorHandler resource,
        ConnectorHandler? token = null)
    {
        using var vault = HttpTaskFixture.Vault(tenant);
        using var tokens = new McpClientCredentialsTokenClient(new HttpClient(token ?? resource, disposeHandler: false));
        using var transport = new ConnectorTransport(new HttpClient(), declarative: new HttpClient(resource, disposeHandler: false));
        var adapter = new HttpTaskAdapter(new(tenant.Db, vault, work.Auth), transport, tokens);
        using var services = new ServiceCollection().AddKeyedSingleton<IToolAdapter>(TaskSpec.HttpHandler, adapter).BuildServiceProvider();
        var authority = new ToolCallAuthority(tenant.Db, tenant.Crypto, tenant.Catalog, work.Auth);
        var store = new ToolCallStore(tenant.Db, tenant.Crypto, authority, work.Auth);
        var gateway = new ToolInvoker(services, authority, work.Artifacts, store);
        return await gateway.InvokeTaskAsync(prepared, default);
    }

    internal static async Task<ToolCallRow?> ReceiptAsync(TestTenant tenant, ExecutionScope scope)
    {
        await using var connection = await Db.OpenAsync(tenant.Db, tenant.Scope, default);
        return await ToolCallStore.ReadAsync(connection, null, scope, default);
    }

    internal static async Task AssertUnknownAsync(TestTenant tenant, BoundActivity work, PreparedTask task)
    {
        var receipt = await ReceiptAsync(tenant, work.Scope);
        Assert.Equal("unknown", receipt?.State);
        Assert.Null(receipt?.Output);
        var outcome = new StepResult("needs_reconciliation", null, null, "tool_outcome_unknown");
        Assert.Equal(outcome, (await work.Journal.CompleteAsync(work.Scope, outcome, default, task)).Value);
        Assert.Equal("needs_reconciliation", (await tenant.Runs.InspectAsync(work.Scope.RunId, default))?.Status);
    }

    internal static async Task ReplaceInputReferenceAsync(NpgsqlDataSource admin, TestTenant tenant, ExecutionScope scope, ArtifactReference input)
    {
        await using var connection = await Db.OpenAsync(admin, tenant.Scope, default);
        await using var cmd = Db.Command(connection, null, scope, """
            UPDATE execution.step_executions SET input_ref=@input
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
            """,
            ("input", PublishedCatalog.Encode(input with
            {
                ArtifactId = Guid.NewGuid()
            })),
            ("node", scope.StepKey));
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
    }

    internal static HttpResponseMessage JsonResponse() =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                orderId = "ORD-1001"
            })
        };

    internal sealed class ConnectorHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }

    internal sealed class RouteSettings : IDisposable
    {
        private const string Origins = "WION_TASK_HTTP_ORIGINS";
        private const string TokenRoutes = "WION_TASK_TOKEN_ROUTES";
        private readonly string? _origins = Environment.GetEnvironmentVariable(Origins);
        private readonly string? _tokens = Environment.GetEnvironmentVariable(TokenRoutes);

        public RouteSettings()
        {
            Environment.SetEnvironmentVariable(Origins, Origin);
            Environment.SetEnvironmentVariable(TokenRoutes, $"{Origin}|https://identity.example.invalid/token|orders|order.read");
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(Origins, _origins);
            Environment.SetEnvironmentVariable(TokenRoutes, _tokens);
        }
    }
}
