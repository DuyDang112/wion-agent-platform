using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IRevokeDeploymentHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        Guid id,
        PublicationActor actor,
        CancellationToken cancellationToken);
}

internal sealed class RevokeDeploymentHandler(DeploymentRevocation revocation) : IRevokeDeploymentHandler
{
    public Task<Result<Unit>> HandleAsync(
        Guid id,
        PublicationActor actor,
        CancellationToken cancellationToken) => revocation.RevokeAsync(id, actor, cancellationToken);
}
