using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetOrgBudgetHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        BudgetLimitRequest request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetOrgBudgetHandler(GovernanceDbContext context) : ISetOrgBudgetHandler
{
    public Task<Result<Unit>> HandleAsync(
        BudgetLimitRequest request,
        string actor,
        CancellationToken cancellationToken) =>
        context.ChangeLifetimeAsync(request, actor, cancellationToken);
}
