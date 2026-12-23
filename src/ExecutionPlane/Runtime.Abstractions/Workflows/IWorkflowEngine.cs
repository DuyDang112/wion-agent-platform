using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.Runtime.Abstractions;

/// <summary>
/// Sends commands to the durable workflow engine and observes executions for reconciliation.
/// </summary>
public interface IWorkflowEngine
{
    /// <summary>
    /// Start from exact admission and verify any already-started execution belongs to it.
    /// </summary>
    Task<Result<WorkflowHandle>> StartAsync(
        WorkflowStart request,
        CancellationToken ct);

    /// <summary>
    /// Deliver a signal carrying the durable command ID.
    /// </summary>
    Task<Result<Unit>> SignalAsync(
        ProjectScope scope,
        Guid runId,
        WorkflowSignal signal,
        CancellationToken ct);

    /// <summary>
    /// Deliver a committed approval notice to the exact mapped execution. Success allows delivery acknowledgement.
    /// </summary>
    Task<Result<Unit>> NotifyApprovalAsync(
        ProjectScope scope,
        Guid runId,
        ApprovalNotice notice,
        bool useUpdate,
        CancellationToken ct) =>
        Task.FromResult(RuntimeErrors.Fail<Unit>("approval_notification_not_supported", ErrorKind.Unavailable));

    /// <summary>
    /// Request cooperative cancellation using the persisted cancellation command ID.
    /// </summary>
    Task<Result<Unit>> RequestCancellationAsync(
        ProjectScope scope,
        Guid runId,
        Guid commandId,
        CancellationToken ct);

    /// <summary>
    /// Read the mapped engine execution for reconciliation.
    /// </summary>
    Task<Result<WorkflowSnapshot>> InspectAsync(
        ProjectScope scope,
        Guid runId,
        CancellationToken ct);
}
