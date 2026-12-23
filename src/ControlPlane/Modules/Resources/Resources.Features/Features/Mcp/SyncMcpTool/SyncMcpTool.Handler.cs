using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface ISyncMcpToolHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        Guid id,
        SyncMcpTool request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SyncMcpToolHandler(McpResourceDiscovery resource) : ISyncMcpToolHandler
{
    public Task<Result<Unit>> HandleAsync(
        Guid id,
        SyncMcpTool request,
        string actor,
        CancellationToken cancellationToken) =>
        resource.SyncAsync(id, request, actor, cancellationToken);
}
