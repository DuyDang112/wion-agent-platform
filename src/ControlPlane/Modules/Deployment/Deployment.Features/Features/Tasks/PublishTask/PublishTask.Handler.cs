using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IPublishTaskHandler : IHandler
{
    Task<Result<TaskPublication>> HandleAsync(
        Guid id,
        long revision,
        PublicationActor actor,
        CancellationToken cancellationToken);
}

internal sealed class PublishTaskHandler(TaskPublisher publisher) : IPublishTaskHandler
{
    public Task<Result<TaskPublication>> HandleAsync(
        Guid id,
        long revision,
        PublicationActor actor,
        CancellationToken cancellationToken) => publisher.PublishAsync(id, revision, actor, cancellationToken);
}
