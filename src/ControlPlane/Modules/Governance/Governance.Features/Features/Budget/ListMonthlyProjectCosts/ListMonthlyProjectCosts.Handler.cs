using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListMonthlyProjectCostsHandler : IHandler
{
    Task<Result<MonthlyProjectCost[]>> HandleAsync(
        DateOnly? month,
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListMonthlyProjectCostsHandler(GovernanceDbContext context)
    : IListMonthlyProjectCostsHandler
{
    public async Task<Result<MonthlyProjectCost[]>> HandleAsync(
        DateOnly? month,
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        var cycle = month ?? BudgetPolicy.CurrentMonth(DateOnly.FromDateTime(DateTime.UtcNow));
        if (cycle.Day != 1 || !GovernanceRules.ValidPage(offset, limit))
        {
            return Result<MonthlyProjectCost[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.ListMonthlyProjectCostsAsync(cycle, offset ?? 0, limit ?? 50, cancellationToken);
        var costs = rows.Select(row => new MonthlyProjectCost(
            row.ProjectId, row.Name, row.LimitUsd, row.ReservedUsd, row.SpentUsd, row.Revision)).ToArray();
        return Result<MonthlyProjectCost[]>.Success(costs);
    }
}
