using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListOrgModelEntitlementsHandler : IHandler
{
    Task<Result<ModelEntitlement[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListOrgModelEntitlementsHandler(GovernanceDbContext context) : IListOrgModelEntitlementsHandler
{
    public Task<Result<ModelEntitlement[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken) =>
        context.ListModelEntitlementsAsync(offset, limit, cancellationToken);
}
