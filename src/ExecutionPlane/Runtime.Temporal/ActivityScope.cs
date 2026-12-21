using WionAgent.Runtime.Abstractions.Dynamic;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using WionAgent.Runtime.Abstractions.Operations;
using Temporalio.Activities;
using Temporalio.Exceptions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Temporal;

/// <summary>Bind activity metadata, create fresh DI scope and heartbeat short-running work.</summary>
public static class ActivityScope
{
    public static async Task<T> RunAsync<T>(IServiceScopeFactory factory, ExecutionScope scope, string activity,
        Func<IServiceProvider, ExecutionScope, CancellationToken, Task<T>> execute)
    {
        var context = ActivityExecutionContext.Current;
        var info = context.Info;
        var route = DynamicExecution.Route(activity switch
        {
            DynamicExecution.PlanActivity => "plan",
            DynamicExecution.AgentActivity => "agent",
            DynamicExecution.ToolActivity => "tool",
            DynamicExecution.BusinessActivity => "activity",
            DynamicExecution.SwitchActivity => "switch",
            DynamicExecution.GraphActivity => "parallel",
            DynamicExecution.ApprovalActivity or DynamicExecution.ApprovalResolveActivity => "approval",
            DynamicExecution.FinishActivity => "end",
            _ => throw new InvalidOperationException("Unregistered activity route.")
        });
        var activityId = DynamicExecution.ActivityId(scope.StepKey);
        if (!DynamicExecution.IsScope(scope) || info.WorkflowId != DefaultExecutionProfile.WorkflowId(scope.Project, scope.RunId)
            || info.Attempt < 1 || string.IsNullOrWhiteSpace(info.WorkflowRunId)
            || info.WorkflowType != DynamicExecution.WorkflowType || info.ActivityType != activity
            || info.WorkflowNamespace != TemporalHost.Namespace
            || info.TaskQueue != DefaultExecutionProfile.Queue(scope.Project, route.Queue)
            || !(activity == DynamicExecution.ApprovalResolveActivity
                ? IsApprovalResolveId(info.ActivityId, activityId)
                : info.ActivityId == activityId))
            throw new ApplicationFailureException("Activity binding denied.", nonRetryable: true);
        var bound = scope with { AttemptNo = info.Attempt };
        using var done = new CancellationTokenSource();
        var pulse = HeartbeatAsync(context, done.Token);
        try
        {
            await using var services = factory.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ProjectScopeSelection>().Bind(scope.Project, route.Pool);
            var auth = services.ServiceProvider.GetRequiredService<IRunActivityAuthorizer>();
            var binding = await auth.BindAsync(new ActivityBinding(bound, info.WorkflowNamespace!, info.WorkflowId!, info.WorkflowRunId!,
                info.ActivityId, info.ActivityType, info.TaskQueue, activity == DynamicExecution.FinishActivity), context.CancellationToken);
            if (!binding.IsSuccess) throw new ApplicationFailureException(binding.Error!.Code, nonRetryable: true);
            var traceParent = (auth as IRunTraceContext)?.TraceParent;
            using var span = ActivityContext.TryParse(traceParent, null, out var parent)
                ? ExecutionTelemetry.Traces.StartActivity("wionagent.activity", ActivityKind.Consumer, parent)
                : ExecutionTelemetry.Traces.StartActivity("wionagent.activity", ActivityKind.Consumer);
            long start = Stopwatch.GetTimestamp();
            try
            {
                var result = await execute(services.ServiceProvider, bound, context.CancellationToken);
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
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await auth.ReleaseAsync(cleanup.Token); } catch (Exception) { /* lease expires; never mask accounting/result */ }
            }
        }
        finally
        {
            await done.CancelAsync();
            try { await pulse; }
            catch (OperationCanceledException) when (done.IsCancellationRequested) { }
        }
    }

    private static bool IsApprovalResolveId(string actual, string id)
    {
        var prefix = id + ":resolve:";
        return actual.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(actual.AsSpan(prefix.Length), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int sequence)
            && sequence is >= 1 and <= 32;
    }

    private static async Task HeartbeatAsync(ActivityExecutionContext context, CancellationToken ct)
    {
        context.Heartbeat(); // No raw data in history.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(ct)) context.Heartbeat();
    }

    public static StepResult Rejected(Error error) =>
        new(error.Kind == ErrorKind.UnknownOutcome ? "needs_reconciliation" : "failed", null, null, error.Code);
}
