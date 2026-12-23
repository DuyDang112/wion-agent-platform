using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IPublishWorkflowHandler : IHandler
{
    Task<Result<PublicationResult>> HandleAsync(
        AuthoringRequest request,
        PublicationActor actor,
        CancellationToken cancellationToken);
}

internal sealed class PublishWorkflowHandler(WorkflowPublication publication) : IPublishWorkflowHandler
{
    public async Task<Result<PublicationResult>> HandleAsync(
        AuthoringRequest request,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        var result = await publication.PublishAsync(request, actor, cancellationToken);
        return result.IsSuccess
            ? Result<PublicationResult>.Success(new PublicationResult(result.Value))
            : Result<PublicationResult>.Failure(result.Error!);
    }
}
