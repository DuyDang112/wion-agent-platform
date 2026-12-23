using Temporalio.Exceptions;
using Temporalio.Workflows;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Temporal;

public sealed partial class DynamicWorkflow
{
    private string? _waitingGate;
    private bool _notified;
    private Guid? _lastNotice;

    // Messages are wake-up hints only. Never use message payload as a business decision.
    [WorkflowSignal(DynamicExecution.ApprovalSignal)]
    public Task ApprovalNotifiedAsync(ApprovalNotice notice)
    {
        Notify(notice);
        return Task.CompletedTask;
    }

    [WorkflowUpdate(DynamicExecution.ApprovalUpdate)]
    public Task<bool> ApprovalNotifyAckAsync(ApprovalNotice notice) => Task.FromResult(Notify(notice));

    private bool Notify(ApprovalNotice notice)
    {
        if (_waitingGate is null || notice.NodeId != _waitingGate || notice.CommandId == Guid.Empty) return false;
        if (_lastNotice == notice.CommandId) return true;
        _lastNotice = notice.CommandId;
        _notified = true;
        return true;
    }

    private async Task<StepResult> AwaitApprovalAsync(WorkflowStart start, CompiledNode node, DynamicNodeRequest request)
    {
        _waitingGate = node.Id;
        _lastNotice = null;
        _notified = false;
        var observed = await Temporalio.Workflows.Workflow.ExecuteActivityAsync<ApprovalObservation>(DynamicExecution.ApprovalActivity,
            [request], Options(start, "approval", node.Id, 20, 3));
        for (var check = 1; check <= 32; check++)
        {
            if (observed.Result is { } done) { _waitingGate = null; return done; }
            var remaining = observed.Deadline.UtcDateTime - Temporalio.Workflows.Workflow.UtcNow;
            // The DB clock is authoritative. A small timer on clock skew prevents a hot loop.
            await Temporalio.Workflows.Workflow.WaitConditionAsync(() => _notified, remaining > TimeSpan.Zero ? remaining : TimeSpan.FromSeconds(1));
            _notified = false;
            var options = Options(start, "approval", node.Id, 20, 3);
            options.ActivityId = DynamicExecution.ActivityId(node.Id) + ":resolve:" + check.ToString(System.Globalization.CultureInfo.InvariantCulture);
            observed = await Temporalio.Workflows.Workflow.ExecuteActivityAsync<ApprovalObservation>(DynamicExecution.ApprovalResolveActivity, [request], options);
        }
        throw new ApplicationFailureException("Approval wake-up bound exceeded.", nonRetryable: true);
    }
}
