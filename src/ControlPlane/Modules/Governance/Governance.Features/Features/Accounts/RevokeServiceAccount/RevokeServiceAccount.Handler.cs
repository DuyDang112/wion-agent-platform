using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IRevokeServiceAccountHandler : IHandler
{
    Task<Result<ServiceAccountInfo>> HandleAsync(
        Guid id,
        RotateServiceAccount request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RevokeServiceAccountHandler(GovernanceDbContext context) : IRevokeServiceAccountHandler
{
    public async Task<Result<ServiceAccountInfo>> HandleAsync(
        Guid id,
        RotateServiceAccount request,
        string actor,
        CancellationToken cancellationToken)
    {
        var changed = await context.ChangeServiceAccountAsync(id, request, true, actor, cancellationToken);
        return changed.IsSuccess
            ? Result<ServiceAccountInfo>.Success(changed.Value.Account)
            : Result<ServiceAccountInfo>.Failure(changed.Error!);
    }
}
