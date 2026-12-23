using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetOrgModelEntitlementHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        Guid id,
        SetModelVersionEnabled request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetOrgModelEntitlementHandler(GovernanceDbContext context) : ISetOrgModelEntitlementHandler
{
    public Task<Result<Unit>> HandleAsync(
        Guid id,
        SetModelVersionEnabled request,
        string actor,
        CancellationToken cancellationToken) =>
        context.ChangeModelEntitlementAsync(id, request, actor, cancellationToken);
}
