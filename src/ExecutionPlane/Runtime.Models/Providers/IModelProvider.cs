using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Models;

/// <summary>
/// Activity-scoped provider protocol for an exact pinned route and a single committed dispatch.
/// </summary>
public interface IModelProvider
{
    /// <summary>
    /// Checks route and credential availability before a budget reservation is made.
    /// </summary>
    Task<Result<Unit>> PrepareAsync(
        ExecutionScope scope,
        PinnedModelRoute route,
        CancellationToken ct);

    /// <summary>
    /// Binds the exact committed permit to the pinned route and rechecks live provider and credential availability.
    /// </summary>
    Task<Result<Unit>> CheckBeforeSendAsync(
        ModelRequest request,
        PinnedModelRoute route,
        ModelDispatchPermit permit,
        CancellationToken ct);

    /// <summary>
    /// Uses the permit bound by live preflight for one attempt. Success reports candidate and usage evidence.
    /// A failure or interruption after entering this method leaves billing unresolved.
    /// </summary>
    Task<Result<ModelResult>> SendAsync(
        ModelRequest request,
        ModelDispatchPermit permit,
        CancellationToken ct);
}
