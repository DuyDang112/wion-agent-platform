using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetOrgMonthlyBudgetHandler : IHandler
{
    Task<Result<MonthlyBudgetSummary>> HandleAsync(
        DateOnly? month,
        CancellationToken cancellationToken);
}

internal sealed class GetOrgMonthlyBudgetHandler(GovernanceDbContext context) : IGetOrgMonthlyBudgetHandler
{
    public Task<Result<MonthlyBudgetSummary>> HandleAsync(
        DateOnly? month,
        CancellationToken cancellationToken) =>
        context.ReadMonthlyAsync(month, cancellationToken);
}
