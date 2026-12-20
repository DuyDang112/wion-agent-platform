using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Durable idempotency boundary for actual mutations.</summary>
public interface IActionReceiptStore
{
    /// <summary>Atomically create pending receipt or return existing; reject changed hash; unique business intent.</summary>
    Task<Result<ActionClaim>> ClaimAsync(ExecutionScope scope, string actionKey, string requestHash, CancellationToken ct);

    /// <summary>Look up confirmed/pending/unknown state before retry.</summary>
    Task<Result<ActionReceipt>> GetAsync(ProjectScope scope, string actionKey, CancellationToken ct);

    /// <summary>Persist confirmed evidence or unresolved state with CAS; never overwrite confirmed with unknown.</summary>
    Task<Result<Unit>> ResolveAsync(ActionReceipt receipt, CancellationToken ct);
}
