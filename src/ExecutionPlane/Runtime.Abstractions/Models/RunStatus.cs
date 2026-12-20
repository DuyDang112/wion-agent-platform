using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Projection of durable engine state; cancellation is not rollback.</summary>
public enum RunStatus
{
    Accepted,
    Running,
    WaitingApproval,
    WaitingExternal,
    CancelRequested,
    Completed,
    Failed,
    Canceled,
    TimedOut,
    NeedsReconciliation
}
