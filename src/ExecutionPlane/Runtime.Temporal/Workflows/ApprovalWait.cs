using System.Globalization;
using Temporalio.Exceptions;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;
using TemporalWorkflow = Temporalio.Workflows.Workflow;

namespace WionAgent.Runtime.Temporal;

internal sealed class ApprovalWait
{
    private string? _waitingGate;
    private bool _notified;
    private Guid? _lastNotice;

    // The message wakes the timer. The resolve activity reads the committed decision.
    internal bool Notify(ApprovalNotice notice)
    {
        if (_waitingGate is null || notice.NodeId != _waitingGate || notice.CommandId == Guid.Empty)
        {
            return false;
        }

        if (_lastNotice == notice.CommandId)
        {
            return true;
        }

        _lastNotice = notice.CommandId;
        _notified = true;
        return true;
    }

    internal async Task<StepResult> WaitAsync(WorkflowStart start, CompiledNode node, DynamicNodeRequest request)
    {
        _waitingGate = node.Id;
        _lastNotice = null;
        _notified = false;
        var observed = await TemporalWorkflow.ExecuteActivityAsync<ApprovalObservation>(
            DynamicExecution.ApprovalActivity,
            [request],
            DynamicActivityOptions.For(start, "approval", node.Id, 20, 3));
        for (var check = 1; check <= 32; check++)
        {
            if (observed.Result is { } done)
            {
                _waitingGate = null;
                return done;
            }

            var remaining = observed.Deadline.UtcDateTime - TemporalWorkflow.UtcNow;
            // The database clock is authoritative. The short timer bounds retries during clock skew.
            await TemporalWorkflow.WaitConditionAsync(
                () => _notified,
                remaining > TimeSpan.Zero ? remaining : TimeSpan.FromSeconds(1));
            _notified = false;

            var options = DynamicActivityOptions.For(start, "approval", node.Id, 20, 3);
            options.ActivityId = DynamicExecution.ActivityId(node.Id) + ":resolve:" + check.ToString(CultureInfo.InvariantCulture);
            observed = await TemporalWorkflow.ExecuteActivityAsync<ApprovalObservation>(
                DynamicExecution.ApprovalResolveActivity,
                [request],
                options);
        }

        throw new ApplicationFailureException("Approval wake-up bound exceeded.", nonRetryable: true);
    }
}
