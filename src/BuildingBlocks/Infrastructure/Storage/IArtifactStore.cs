using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Encrypted scoped object storage.</summary>
public interface IArtifactStore
{
    /// <summary>Validate size/type, hash bytes and use server-derived scoped object key; stage orphan cleanup.</summary>
    Task<Result<ArtifactReference>> PutAsync(ProjectScope scope, Guid runId, Stream content, string mediaType, CancellationToken ct);

    /// <summary>Authorize metadata, verify retention/hash; caller disposes stream.</summary>
    Task<Result<Stream>> OpenReadAsync(ProjectScope scope, ArtifactReference reference, CancellationToken ct);

    /// <summary>Apply retention and legal hold; retain required ledger/audit metadata.</summary>
    Task<Result<Unit>> DeleteExpiredAsync(ProjectScope scope, Guid artifactId, CancellationToken ct);
}
