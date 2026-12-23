using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Testing;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Abstractions.Operations;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class BoundActivityContextTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ConcurrentActivitiesUseTheirOwnTraceAndReleaseTheirOwnLease()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var firstTenant = await fixture.NewTenantAsync(timeout.Token);
        using var secondTenant = await fixture.NewTenantAsync(timeout.Token);
        var rules = new PublishedRuleFixture(fixture);
        var (firstDeployment, _) = await rules.PublishAsync(firstTenant);
        var (secondDeployment, _) = await rules.PublishAsync(secondTenant);
        var first = await AdmitAsync(firstTenant, firstDeployment);
        var second = await AdmitAsync(secondTenant, secondDeployment);

        await using var services = CreateServices(firstTenant, secondTenant);
        var activitySource = ExecutionTelemetry.Traces;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source == activitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };
        ActivitySource.AddActivityListener(listener);

        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondHeartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstEnv = CreateActivityEnvironment(first.Start, 2);
        var secondEnv = CreateActivityEnvironment(second.Start, 3, secondHeartbeat);

        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var firstRun = RunAsync(
            firstEnv,
            scopes,
            first,
            firstStarted,
            token => Task.Delay(Timeout.InfiniteTimeSpan, token).WaitAsync(timeout.Token));
        var secondRun = RunAsync(
            secondEnv,
            scopes,
            second,
            secondStarted,
            _ => finishSecond.Task.WaitAsync(timeout.Token));

        try
        {
            var ready = Task.WhenAll(firstStarted.Task, secondStarted.Task, secondHeartbeat.Task);
            var completed = await Task.WhenAny(ready, firstRun, secondRun).WaitAsync(timeout.Token);
            await completed;
            Assert.Same(ready, completed);

            Assert.True(await HasLiveLeaseAsync(firstTenant, first.Start, 2));
            Assert.True(await HasLiveLeaseAsync(secondTenant, second.Start, 3));

            firstEnv.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await firstRun);
            Assert.False(await HasLiveLeaseAsync(firstTenant, first.Start, 2));
            Assert.True(await HasLiveLeaseAsync(secondTenant, second.Start, 3));
        }
        finally
        {
            finishSecond.TrySetResult();
            if (!firstRun.IsCompleted)
            {
                firstEnv.Cancel();
            }
        }

        Assert.Equal(3, await secondRun);
        Assert.False(await HasLiveLeaseAsync(secondTenant, second.Start, 3));
    }

    private static ServiceProvider CreateServices(
        TestTenant first,
        TestTenant second) =>
        new ServiceCollection()
            .AddScoped<ProjectScopeSelection>()
            .AddScoped<IRunActivityAuthorizer>(services =>
            {
                var selection = services.GetRequiredService<ProjectScopeSelection>();
                var tenant = new[] { first, second }.Single(tenant => tenant.Scope == selection.Scope);
                Assert.Equal("task", selection.Pool);
                return new RunActivityAuthorizer(tenant.Db, tenant.EnvironmentFor(selection.Pool!), tenant.Catalog);
            })
            .BuildServiceProvider(validateScopes: true);

    private static async Task<(WorkflowStart Start, ActivityContext Trace)> AdmitAsync(
        TestTenant tenant,
        Guid deployment)
    {
        using var trace = new Activity("bound-activity-test")
            .SetIdFormat(ActivityIdFormat.W3C)
            .SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)
            .Start();
        var result = await tenant.Runs.AdmitDynamicAsync(
            Guid.NewGuid(),
            deployment,
            0,
            """{"orderId":"ORD-1","amount":2500}""",
            default);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return (result.Value, trace.Context);
    }

    private static ActivityEnvironment CreateActivityEnvironment(
        WorkflowStart start,
        int attempt,
        TaskCompletionSource? periodicHeartbeat = null)
    {
        var heartbeats = 0;
        return new ActivityEnvironment
        {
            Info = ActivityEnvironment.DefaultInfo with
            {
                ActivityId = DynamicExecution.ActivityId("check"),
                ActivityType = DynamicExecution.TaskActivity,
                Attempt = attempt,
                TaskQueue = ExecutionTopology.Queue(start.Scope, ExecutionTopology.TaskQueue),
                WorkflowId = ExecutionTopology.WorkflowId(start.Scope, start.RunId),
                WorkflowRunId = Guid.NewGuid().ToString(),
                WorkflowNamespace = TemporalHost.Namespace,
                WorkflowType = DynamicExecution.WorkflowType
            },
            Heartbeater = details =>
            {
                Assert.Empty(details);
                if (Interlocked.Increment(ref heartbeats) == 2)
                {
                    periodicHeartbeat?.TrySetResult();
                }
            }
        };
    }

    private static Task<int> RunAsync(
        ActivityEnvironment environment,
        IServiceScopeFactory services,
        (WorkflowStart Start, ActivityContext Trace) admitted,
        TaskCompletionSource started,
        Func<CancellationToken, Task> execute) =>
        environment.RunAsync(() => ActivityScope.RunAsync(
            services,
            DynamicExecution.Scope(admitted.Start, "check"),
            DynamicExecution.TaskActivity,
            async (scopeServices, scope, ct) =>
            {
                Assert.Equal(admitted.Start.Scope, scope.Project);
                Assert.Equal(admitted.Start.RunId, scope.RunId);
                Assert.Equal(environment.Info.Attempt, scope.AttemptNo);
                Assert.Equal(admitted.Trace.TraceId, Activity.Current?.TraceId);
                Assert.Equal(admitted.Trace.SpanId, Activity.Current?.ParentSpanId);

                var authority = scopeServices.GetRequiredService<IRunActivityAuthorizer>();
                Assert.True((await authority.CheckAsync(scope, ct)).IsSuccess);
                started.SetResult();
                await execute(ct);
                return scope.AttemptNo;
            }));

    private static async Task<bool> HasLiveLeaseAsync(
        TestTenant tenant,
        WorkflowStart start,
        int attempt)
    {
        await using var connection = await Db.OpenAsync(tenant.Db, tenant.Scope, default);
        await using var command = Db.Command(connection, null, tenant.Scope, start.RunId, """
            SELECT expires_at>clock_timestamp() FROM execution.activity_leases
            WHERE org=@org AND project=@project AND run_id=@run AND activity_id=@activity AND attempt=@attempt
            """,
            ("activity", DynamicExecution.ActivityId("check")),
            ("attempt", attempt));
        return Assert.IsType<bool>(await command.ExecuteScalarAsync());
    }
}
