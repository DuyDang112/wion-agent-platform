using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IPublishDraftHandler : IHandler
{
    Task<Result<PublicationResult>> HandleAsync(
        Guid id,
        RevisionRequest request,
        PublicationActor actor,
        CancellationToken cancellationToken);
}

internal sealed class PublishDraftHandler(WorkflowPublication publication) : IPublishDraftHandler
{
    public async Task<Result<PublicationResult>> HandleAsync(
        Guid id,
        RevisionRequest request,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        var result = await publication.PublishDraftAsync(
            new WorkflowDraftRevision(id, request.ExpectedRevision), actor, cancellationToken);
        return result.IsSuccess
            ? Result<PublicationResult>.Success(new PublicationResult(result.Value))
            : Result<PublicationResult>.Failure(result.Error!);
    }
}
