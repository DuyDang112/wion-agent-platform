using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IAdmitRunHandler : IHandler
{
    Task<Result<RunAccepted>> HandleAsync(
        AdmitRunRequest request,
        string prefix,
        CancellationToken cancellationToken);
}

internal sealed class AdmitRunHandler(PostgresRunStore execution) : IAdmitRunHandler
{
    public async Task<Result<RunAccepted>> HandleAsync(
        AdmitRunRequest request,
        string prefix,
        CancellationToken cancellationToken)
    {
        var result = await execution.AdmitDynamicAsync(
            request.RunId,
            request.DeploymentId,
            request.BudgetUsd,
            request.Input.GetRawText(),
            cancellationToken,
            request.ConversationId);
        return result.IsSuccess
            ? Result<RunAccepted>.Success(new(request.RunId, request.DeploymentId, $"{prefix}/runs/{request.RunId}"))
            : Result<RunAccepted>.Failure(result.Error!);
    }
}
