using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface ISetMcpConnectionHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        Guid id,
        SetMcpConnection request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetMcpConnectionHandler(McpConnectionMutation resource) : ISetMcpConnectionHandler
{
    public Task<Result<Unit>> HandleAsync(
        Guid id,
        SetMcpConnection request,
        string actor,
        CancellationToken cancellationToken) =>
        resource.SetAsync(id, request, actor, cancellationToken);
}
