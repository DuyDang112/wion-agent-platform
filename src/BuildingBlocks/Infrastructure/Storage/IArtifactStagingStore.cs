using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Pre-admission input staging and transactional attachment.</summary>
public interface IArtifactStagingStore
{
    /// <summary>Write bounded encrypted bytes and staged metadata; authorize project, compute digest, define orphan TTL.</summary>
    Task<Result<StagedArtifact>> StageAsync(ProjectScope scope, Stream content, string mediaType, CancellationToken ct);

    /// <summary>Bind staged metadata to run within admission transaction; recheck scope, digest and expiry; no blob network calls in transaction.</summary>
    Task<Result<Unit>> AttachAsync(ISqlSession session, StagedArtifact artifact, Guid runId, CancellationToken ct);
}
