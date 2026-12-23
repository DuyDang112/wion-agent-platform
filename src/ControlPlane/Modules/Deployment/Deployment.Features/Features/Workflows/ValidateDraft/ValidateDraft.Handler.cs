using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IValidateDraftHandler : IHandler
{
    Task<Result<CompilationPreview>> HandleAsync(
        Guid id,
        RevisionRequest request,
        CancellationToken cancellationToken);
}

internal sealed class ValidateDraftHandler(WorkflowPublication publication) : IValidateDraftHandler
{
    public async Task<Result<CompilationPreview>> HandleAsync(
        Guid id,
        RevisionRequest request,
        CancellationToken cancellationToken)
    {
        var result = await publication.ValidateDraftAsync(
            new WorkflowDraftRevision(id, request.ExpectedRevision), cancellationToken);
        return result.IsSuccess
            ? Result<CompilationPreview>.Success(CompilationPreview.From(result.Value))
            : Result<CompilationPreview>.Failure(result.Error!);
    }
}
