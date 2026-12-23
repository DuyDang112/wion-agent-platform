using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>A2A asynchronous task port.</summary>
public interface IRemoteAgentClient
{
    /// <summary>Submit with stable message ID; ambiguous acceptance requires lookup/reconciliation.</summary>
    Task<Result<RemoteTaskReference>> SubmitAsync(RemoteAgentRequest request, CancellationToken ct);

    /// <summary>Poll persisted task; short activity, not a long-lived worker thread.</summary>
    Task<Result<RemoteTaskSnapshot>> GetAsync(RemoteTaskReference task, CancellationToken ct);

    /// <summary>Request cancellation; do not infer absence of side effects.</summary>
    Task<Result<Unit>> CancelAsync(RemoteTaskReference task, CancellationToken ct);
}
