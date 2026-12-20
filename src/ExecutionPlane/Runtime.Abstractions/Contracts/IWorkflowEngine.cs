using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Durable engine client; not the deterministic workflow implementation.</summary>
public interface IWorkflowEngine
{
    /// <summary>Idempotently start using stable organization/run workflow ID; confirm already-started belongs to same run.</summary>
    Task<Result<WorkflowHandle>> StartAsync(WorkflowStart request, CancellationToken ct);

    /// <summary>Deduplicate durable command ID across Continue-As-New.</summary>
    Task<Result<Unit>> SignalAsync(ProjectScope scope, Guid runId, WorkflowSignal signal, CancellationToken ct);

    /// <summary>Request cooperative cancellation; reconcile in-flight mutations.</summary>
    Task<Result<Unit>> RequestCancellationAsync(ProjectScope scope, Guid runId, Guid commandId, CancellationToken ct);

    /// <summary>Read authoritative engine state for reconciliation.</summary>
    Task<Result<WorkflowSnapshot>> InspectAsync(ProjectScope scope, Guid runId, CancellationToken ct);
}
