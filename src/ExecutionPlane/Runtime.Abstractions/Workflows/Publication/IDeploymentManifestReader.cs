using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Cross-plane immutable manifest port.</summary>
public interface IDeploymentManifestReader
{
    /// <summary>Return authorized immutable deployment including pinned dependencies; activity only.</summary>
    Task<Result<DeploymentManifest>> GetAsync(ProjectScope scope, Guid deploymentId, CancellationToken ct);
}
