using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetProjectMonthlyBudgetHandler : IHandler
{
    Task<Result<MonthlyBudgetSummary>> HandleAsync(
        DateOnly? month,
        CancellationToken cancellationToken);
}

internal sealed class GetProjectMonthlyBudgetHandler(GovernanceDbContext context) : IGetProjectMonthlyBudgetHandler
{
    public Task<Result<MonthlyBudgetSummary>> HandleAsync(
        DateOnly? month,
        CancellationToken cancellationToken) =>
        context.ReadMonthlyAsync(month, cancellationToken);
}
