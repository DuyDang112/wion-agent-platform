using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetOrgMonthlyBudgetHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        MonthlyBudgetLimit request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetOrgMonthlyBudgetHandler(GovernanceDbContext context) : ISetOrgMonthlyBudgetHandler
{
    public Task<Result<Unit>> HandleAsync(
        MonthlyBudgetLimit request,
        string actor,
        CancellationToken cancellationToken) =>
        context.ChangeMonthlyAsync(request, actor, cancellationToken);
}
