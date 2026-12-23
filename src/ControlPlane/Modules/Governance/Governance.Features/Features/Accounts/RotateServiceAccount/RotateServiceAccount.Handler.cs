using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IRotateServiceAccountHandler : IHandler
{
    Task<Result<IssuedServiceAccount>> HandleAsync(
        Guid id,
        RotateServiceAccount request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RotateServiceAccountHandler(GovernanceDbContext context) : IRotateServiceAccountHandler
{
    public async Task<Result<IssuedServiceAccount>> HandleAsync(
        Guid id,
        RotateServiceAccount request,
        string actor,
        CancellationToken cancellationToken)
    {
        var changed = await context.ChangeServiceAccountAsync(id, request, false, actor, cancellationToken);
        return changed.IsSuccess
            ? Result<IssuedServiceAccount>.Success(changed.Value)
            : Result<IssuedServiceAccount>.Failure(changed.Error!);
    }
}
