using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public interface IPublishedExecutionReader
{
    Task<Result<PublishedExecutionSnapshot>> ReadAsync(ProjectScope scope, Guid deploymentId, CancellationToken ct);
}
