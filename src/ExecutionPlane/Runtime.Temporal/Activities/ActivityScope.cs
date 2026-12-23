using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using Temporalio.Exceptions;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Abstractions.Operations;

namespace WionAgent.Runtime.Temporal;

/// <summary>
/// Binds verified Temporal metadata to a fresh activity scope and owns heartbeat and lease cleanup.
/// </summary>
public static class ActivityScope
{
    public static async Task<T> RunAsync<T>(
        IServiceScopeFactory factory,
        ExecutionScope scope,
        string activity,
        Func<IServiceProvider, ExecutionScope, CancellationToken, Task<T>> execute)
    {
        var context = ActivityExecutionContext.Current;
        var (binding, pool) = ReadBinding(context.Info, scope, activity);

        using var done = new CancellationTokenSource();
        var pulse = HeartbeatAsync(context, done.Token);
        try
        {
            await using var services = factory.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ProjectScopeSelection>().Bind(scope.Project, pool);
            var authority = services.ServiceProvider.GetRequiredService<IRunActivityAuthorizer>();
            var bound = await authority.BindAsync(binding, context.CancellationToken);
            if (!bound.IsSuccess)
            {
                throw new ApplicationFailureException(bound.Error!.Code, nonRetryable: true);
            }

            return await RunBoundAsync(
                services.ServiceProvider,
                authority,
                bound.Value,
                execute,
                context.CancellationToken);
        }
        finally
        {
            await done.CancelAsync();
            try
            {
                await pulse;
            }
            catch (OperationCanceledException) when (done.IsCancellationRequested)
            {
            }
        }
    }

    private static (ActivityBinding Binding, string Pool) ReadBinding(
        ActivityInfo info,
        ExecutionScope scope,
        string activity)
    {
        var route = DynamicExecution.Route(activity switch
        {
            DynamicExecution.PlanActivity => "plan",
            DynamicExecution.AgentActivity => "agent",
            DynamicExecution.TaskActivity => "task",
            DynamicExecution.SwitchActivity => "switch",
            DynamicExecution.GraphActivity => "join",
            DynamicExecution.ApprovalActivity or DynamicExecution.ApprovalResolveActivity => "approval",
            DynamicExecution.FinishActivity => "end",
            _ => throw new InvalidOperationException("Unregistered activity route.")
        });

        var activityId = DynamicExecution.ActivityId(scope.StepKey);
        if (!DynamicExecution.IsScope(scope) || info.WorkflowId != ExecutionTopology.WorkflowId(scope.Project, scope.RunId)
            || info.Attempt < 1 || string.IsNullOrWhiteSpace(info.WorkflowRunId)
            || info.WorkflowType != DynamicExecution.WorkflowType
            || info.ActivityType != activity
            || info.WorkflowNamespace != TemporalHost.Namespace
            || info.TaskQueue != ExecutionTopology.Queue(scope.Project, route.Queue)
            || !(activity == DynamicExecution.ApprovalResolveActivity
                ? IsApprovalResolveId(info.ActivityId, activityId)
                : info.ActivityId == activityId))
        {
            throw new ApplicationFailureException("Activity binding denied.", nonRetryable: true);
        }

        var attemptScope = scope with
        {
            AttemptNo = info.Attempt
        };
        var binding = new ActivityBinding(
            attemptScope,
            info.WorkflowNamespace!,
            info.WorkflowId!,
            info.WorkflowRunId!,
            info.ActivityId,
            info.ActivityType,
            info.TaskQueue,
            activity == DynamicExecution.FinishActivity)
        {
            WorkflowType = info.WorkflowType
        };
        return (binding, route.Pool);
    }

    private static async Task<T> RunBoundAsync<T>(
        IServiceProvider services,
        IRunActivityAuthorizer authority,
        BoundActivityContext bound,
        Func<IServiceProvider, ExecutionScope, CancellationToken, Task<T>> execute,
        CancellationToken ct)
    {
        Activity? span = null;
        try
        {
            span = ActivityContext.TryParse(bound.TraceParent, null, out var parent)
                ? ExecutionTelemetry.Traces.StartActivity("wionagent.activity", ActivityKind.Consumer, parent)
                : ExecutionTelemetry.Traces.StartActivity("wionagent.activity", ActivityKind.Consumer);
            return await ExecuteAsync(services, bound.Scope, execute, ct);
        }
        finally
        {
            using (span)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    await authority.ReleaseAsync(cleanup.Token);
                }
                catch (Exception)
                {
                    // The lease expires on its own. Preserve the activity outcome.
                }
            }
        }
    }

    private static async Task<T> ExecuteAsync<T>(
        IServiceProvider services,
        ExecutionScope scope,
        Func<IServiceProvider, ExecutionScope, CancellationToken, Task<T>> execute,
        CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            var result = await execute(services, scope, ct);
            ExecutionTelemetry.Record("activity_ok", start);
            return result;
        }
        catch (DynamicExecutionRejectedException error)
        {
            ExecutionTelemetry.Record("activity_error", start);
            throw new ApplicationFailureException(error.Message, nonRetryable: true);
        }
        catch
        {
            ExecutionTelemetry.Record("activity_error", start);
            throw;
        }
    }

    private static bool IsApprovalResolveId(
        string actual,
        string id)
    {
        var prefix = id + ":resolve:";
        return actual.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(actual.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var sequence)
            && sequence is >= 1 and <= 32;
    }

    private static async Task HeartbeatAsync(
        ActivityExecutionContext context,
        CancellationToken ct)
    {
        context.Heartbeat(); // Keep heartbeat details empty.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(ct))
        {
            context.Heartbeat();
        }
    }
}
