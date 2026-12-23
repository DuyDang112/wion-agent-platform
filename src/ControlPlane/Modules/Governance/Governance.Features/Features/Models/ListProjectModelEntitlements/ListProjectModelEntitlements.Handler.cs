using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListProjectModelEntitlementsHandler : IHandler
{
    Task<Result<ModelEntitlement[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListProjectModelEntitlementsHandler(GovernanceDbContext context)
    : IListProjectModelEntitlementsHandler
{
    public Task<Result<ModelEntitlement[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken) =>
        context.ListModelEntitlementsAsync(offset, limit, cancellationToken);
}
