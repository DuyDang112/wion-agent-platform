using Temporalio.Common;
using Temporalio.Workflows;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Temporal;

internal static class DynamicActivityOptions
{
    internal static ActivityOptions For(WorkflowStart start, string kind, string id, int seconds, int attempts) =>
        new()
        {
            TaskQueue = ExecutionTopology.Queue(start.Scope, DynamicExecution.Route(kind).Queue),
            ActivityId = DynamicExecution.ActivityId(id),
            CancellationType = ActivityCancellationType.WaitCancellationCompleted,
            StartToCloseTimeout = TimeSpan.FromSeconds(seconds),
            ScheduleToCloseTimeout = TimeSpan.FromMinutes(2),
            HeartbeatTimeout = TimeSpan.FromSeconds(12),
            RetryPolicy = new RetryPolicy { MaximumAttempts = attempts, InitialInterval = TimeSpan.FromSeconds(1) }
        };
}
