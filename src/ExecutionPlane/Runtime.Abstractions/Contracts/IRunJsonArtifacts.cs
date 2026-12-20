using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public interface IRunJsonArtifacts
{
    /// <summary>Authorize exact run/step, verify immutable reference and bounded strict JSON.</summary>
    Task<Result<string>> ReadAsync(ExecutionScope scope, ArtifactReference reference, CancellationToken ct);
    /// <summary>Save immutable same-ID/same-bytes scoped JSON; conflict on different bytes.</summary>
    Task<Result<ArtifactReference>> SaveAsync(ExecutionScope scope, Guid artifactId, string json, CancellationToken ct);
}
