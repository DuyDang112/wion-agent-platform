using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Live execution authorization and emergency revocation.</summary>
public interface IExecutionPolicy
{
    /// <summary>Require current entitlement plus pinned policy; fail closed on revocation or experiment mutation.</summary>
    Task<Result<Unit>> CheckAsync(ExecutionScope scope, Guid capabilityVersionId, bool mutation, CancellationToken ct);
}
