using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;
/// <summary>Single transactional owner of dispatch receipts and run-level cost reservations.</summary>
public interface IModelCallStore
{
    /// <summary>Read existing receipt under current run authority.</summary>
    Task<Result<ModelCallReceipt?>> ReadAsync(ExecutionScope scope, Guid callId, CancellationToken ct);
    /// <summary>Atomically claim once and reserve maximum cost. A duplicate never returns a fresh send permit.</summary>
    Task<Result<ModelCallAdmission>> ClaimAsync(ModelRequest request, string fingerprint, ModelCostQuote quote, CancellationToken ct);
    /// <summary>Fenced atomic terminal receipt and known usage settlement. Unknown usage remains reserved.</summary>
    Task<Result<Unit>> CompleteAsync(ModelDispatchPermit permit, ModelResult result, Error? rejection, bool overBound, CancellationToken ct);
    /// <summary>Only the original sender may release a reservation proven unsent.</summary>
    Task<Result<Unit>> AbortBeforeSendAsync(ModelDispatchPermit permit, Error error, CancellationToken ct);
    /// <summary>Never release liability or overwrite a terminal receipt on ambiguity.</summary>
    Task<Result<Unit>> MarkUnknownAsync(ModelDispatchPermit permit, CancellationToken ct);
}
