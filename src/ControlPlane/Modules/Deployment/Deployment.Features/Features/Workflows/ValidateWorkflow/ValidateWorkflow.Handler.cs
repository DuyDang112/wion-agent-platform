using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IValidateWorkflowHandler : IHandler
{
    Task<Result<CompilationPreview>> HandleAsync(
        AuthoringRequest request,
        CancellationToken cancellationToken);
}

internal sealed class ValidateWorkflowHandler(WorkflowPublication publication) : IValidateWorkflowHandler
{
    public async Task<Result<CompilationPreview>> HandleAsync(
        AuthoringRequest request,
        CancellationToken cancellationToken)
    {
        var result = await publication.ValidateAsync(request, cancellationToken);
        return result.IsSuccess
            ? Result<CompilationPreview>.Success(CompilationPreview.From(result.Value))
            : Result<CompilationPreview>.Failure(result.Error!);
    }
}
