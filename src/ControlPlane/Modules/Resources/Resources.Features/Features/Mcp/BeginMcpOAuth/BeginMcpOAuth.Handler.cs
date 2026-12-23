using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IBeginMcpOAuthHandler : IHandler
{
    Task<Result<McpAuthorization>> HandleAsync(
        BeginMcpOAuth request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class BeginMcpOAuthHandler(McpOAuthState resource) : IBeginMcpOAuthHandler
{
    public Task<Result<McpAuthorization>> HandleAsync(
        BeginMcpOAuth request,
        string actor,
        CancellationToken cancellationToken) =>
        resource.BeginAsync(request, actor, cancellationToken);
}
