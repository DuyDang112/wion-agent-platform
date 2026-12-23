using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface ICompleteMcpOAuthHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        CompleteMcpOAuth request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class CompleteMcpOAuthHandler(McpResourceOAuth resource) : ICompleteMcpOAuthHandler
{
    public Task<Result<Unit>> HandleAsync(
        CompleteMcpOAuth request,
        string actor,
        CancellationToken cancellationToken) =>
        resource.CompleteAsync(request, actor, cancellationToken);
}
