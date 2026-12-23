using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Persistence boundary for workflow-controlled approvals.</summary>
public interface IApprovalCoordinator
{
    /// <summary>Persist pending approval; stable ID, hash and expiry.</summary>
    Task<Result<Unit>> RecordRequestAsync(ApprovalRequest request, CancellationToken ct);

    /// <summary>Persist engine-confirmed first valid decision, not optimistic HTTP acceptance.</summary>
    Task<Result<Unit>> RecordDecisionAsync(ProjectScope scope, ApprovalDecision decision, CancellationToken ct);
}
