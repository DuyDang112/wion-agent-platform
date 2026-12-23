using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Deployment.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IValidateTaskHandler : IHandler
{
    Task<Result<TaskPublication>> HandleAsync(
        TaskDefinition request,
        CancellationToken cancellationToken);
}

internal sealed class ValidateTaskHandler(TaskPublisher publisher) : IValidateTaskHandler
{
    public Task<Result<TaskPublication>> HandleAsync(
        TaskDefinition request,
        CancellationToken cancellationToken) => publisher.ValidateAsync(request, cancellationToken);
}
