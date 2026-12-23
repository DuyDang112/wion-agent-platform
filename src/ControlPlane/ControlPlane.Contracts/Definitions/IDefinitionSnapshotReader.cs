using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Contracts.Definitions;

public sealed record DefinitionDraftSnapshot(
    ProjectScope Scope,
    Guid Id,
    string Kind,
    long Revision,
    string Body,
    Guid? PublishedDeployment,
    long? PublishedRevision);

/// <summary>
/// Reads an unarchived draft at the requested revision within the bound project scope.
/// </summary>
public interface IDefinitionSnapshotReader
{
    Task<DefinitionDraftSnapshot?> ReadAsync(
        Guid id,
        string kind,
        long revision,
        CancellationToken cancellationToken);
}
