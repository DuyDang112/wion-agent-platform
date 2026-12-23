using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetProjectMonthlyBudgetHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        MonthlyBudgetLimit request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetProjectMonthlyBudgetHandler(GovernanceDbContext context) : ISetProjectMonthlyBudgetHandler
{
    public Task<Result<Unit>> HandleAsync(
        MonthlyBudgetLimit request,
        string actor,
        CancellationToken cancellationToken) =>
        context.ChangeMonthlyAsync(request, actor, cancellationToken);
}
