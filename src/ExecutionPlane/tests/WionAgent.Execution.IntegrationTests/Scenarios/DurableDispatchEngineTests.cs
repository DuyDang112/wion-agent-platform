using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.DurableDispatch.Worker;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class DurableDispatchEngineTests(ExecutionFixture fixture)
{
    [E2ETheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task StartAcknowledgementPreservesTheExactEngineMapping(
        bool bindBeforeAck,
        bool mismatchedAck)
    {
        using var tenant = await fixture.NewTenantAsync();
        var deployment = await fixture.PublishAsync(tenant, fixture.Definitions.Read("refund-dynamic"));
        var admission = await tenant.Runs.AdmitDynamicAsync(
            Guid.NewGuid(),
            deployment,
            0.05m,
            ExecutionFixture.Eligible,
            default);
        Assert.True(admission.IsSuccess, admission.Error?.Code);

        var start = admission.Value;
        var engineId = Guid.NewGuid().ToString("N");
        var acknowledgementId = mismatchedAck ? Guid.NewGuid().ToString("N") : engineId;
        var plan = new BoundActivity(tenant, start, engineId, DynamicExecution.PlanStep, "plan");
        var engine = new StartEngine(acknowledgementId, bindBeforeAck ? plan.BindAsync : null);
        await using var services = CreateServices(tenant);
        using var dispatcher = new DurableDispatchService(
            services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<DurableDispatchService>.Instance,
            () => throw new InvalidOperationException("The test supplies its own workflow engine."));

        await dispatcher.DispatchProjectAsync(tenant.Scope, _ => engine, default);

        Assert.Equal(start, Assert.Single(engine.Requests));
        var run = await tenant.Runs.InspectAsync(start.RunId, default);
        Assert.Equal("running", run!.Status);
        Assert.Equal(engineId, run.TemporalRunId);
        Assert.Equal(mismatchedAck ? "pending" : "sent", await ReadCommandStateAsync(start));
        if (!bindBeforeAck)
        {
            await plan.BindAsync();
        }

        var wrongRun = new BoundActivity(
            tenant,
            start,
            Guid.NewGuid().ToString("N"),
            DynamicExecution.PlanStep,
            "plan",
            attempt: 2);
        Assert.False((await wrongRun.TryBindAsync()).IsSuccess);
    }

    private static ServiceProvider CreateServices(TestTenant tenant) => new ServiceCollection()
        .AddScoped<ProjectScopeSelection>()
        .AddScoped(sp =>
        {
            Assert.Equal(tenant.Scope, sp.GetRequiredService<ProjectScopeSelection>().Scope);
            return tenant.EnvironmentFor("dispatch");
        })
        .AddSingleton(tenant.Db)
        .AddSingleton(tenant.Catalog)
        .AddSingleton(tenant.Crypto)
        .AddScoped<RunActivityAuthorizer>()
        .AddScoped<IWorkflowAdmissionReader, PostgresRunStore>()
        .AddScoped<PostgresOutbox>()
        .BuildServiceProvider(validateScopes: true);

    private async Task<string?> ReadCommandStateAsync(WorkflowStart start)
    {
        await using var connection = await fixture.Admin.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT state FROM execution.outbox
            WHERE org=@org AND project=@project AND run_id=@run AND kind='start'
            """,
            connection);
        command.Parameters.AddWithValue("org", start.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", start.Scope.ProjectId);
        command.Parameters.AddWithValue("run", start.RunId);
        return (string?)await command.ExecuteScalarAsync();
    }

    private sealed class StartEngine(
        string acknowledgementId,
        Func<Task>? bindBeforeAck) : IWorkflowEngine
    {
        internal List<WorkflowStart> Requests { get; } = [];

        public async Task<Result<WorkflowHandle>> StartAsync(
            WorkflowStart request,
            CancellationToken ct)
        {
            Requests.Add(request);
            if (bindBeforeAck is not null)
            {
                await bindBeforeAck();
            }

            return Result<WorkflowHandle>.Success(new(
                request.RunId,
                ExecutionTopology.WorkflowId(request.Scope, request.RunId),
                acknowledgementId));
        }

        public Task<Result<Unit>> SignalAsync(
            ProjectScope scope,
            Guid runId,
            WorkflowSignal signal,
            CancellationToken ct) => throw new NotSupportedException();

        public Task<Result<Unit>> RequestCancellationAsync(
            ProjectScope scope,
            Guid runId,
            Guid commandId,
            CancellationToken ct) => throw new NotSupportedException();

        public Task<Result<WorkflowSnapshot>> InspectAsync(
            ProjectScope scope,
            Guid runId,
            CancellationToken ct) =>
            Task.FromResult(Result<WorkflowSnapshot>.Success(new(
                new(runId, ExecutionTopology.WorkflowId(scope, runId), acknowledgementId),
                RunStatus.Running,
                0,
                DateTimeOffset.UtcNow)));
    }
}
