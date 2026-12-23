using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IDiscoverMcpToolsHandler : IHandler
{
    Task<Result<McpDiscoveryResponse>> HandleAsync(
        Guid id,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class DiscoverMcpToolsHandler(McpResourceDiscovery resource) : IDiscoverMcpToolsHandler
{
    public Task<Result<McpDiscoveryResponse>> HandleAsync(
        Guid id,
        string actor,
        CancellationToken cancellationToken) =>
        resource.ListAsync(id, actor, cancellationToken);
}
