using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Tools;

internal sealed record ToolClaim(bool MayDispatch, ArtifactReference? Output);

internal interface IToolCallStore
{
    /// <summary>
    /// Returns dispatch authority only after a new claim commits for this invocation and prepared route.
    /// </summary>
    Task<Result<ToolClaim>> ClaimAsync(
        ToolInvocation invocation,
        ToolDispatch dispatch,
        bool allowNewDispatch,
        CancellationToken ct);

    /// <summary>
    /// Rechecks the claim and commits the output artifact with the confirmed receipt.
    /// </summary>
    Task<Result<ArtifactReference>> ConfirmAsync(
        ToolInvocation invocation,
        ToolDispatch dispatch,
        string json,
        CancellationToken ct);

    Task MarkUnknownAsync(
        ExecutionScope scope,
        CancellationToken ct);
}
