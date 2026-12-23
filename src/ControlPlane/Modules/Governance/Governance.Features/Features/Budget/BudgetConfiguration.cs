using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class BudgetConfiguration
{
    internal static async Task<Result<ProjectBudgetSummary>> ReadLifetimeAsync(
        this GovernanceDbContext context,
        CancellationToken cancellationToken)
    {
        var row = await context.Set<BudgetAccountsRow>()
            .AsNoTracking()
            .Select(row => new ProjectBudgetSummary(row.LimitUsd, row.ReservedUsd, row.SpentUsd, row.Blocked))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null
            ? Result<ProjectBudgetSummary>.Failure(GovernanceErrors.Missing)
            : Result<ProjectBudgetSummary>.Success(row);
    }

    internal static async Task<Result<MonthlyBudgetSummary>> ReadMonthlyAsync(
        this GovernanceDbContext context,
        DateOnly? month,
        CancellationToken cancellationToken)
    {
        var cycle = month ?? BudgetPolicy.CurrentMonth(DateOnly.FromDateTime(DateTime.UtcNow));
        if (cycle.Day != 1)
        {
            return Result<MonthlyBudgetSummary>.Failure(GovernanceErrors.Invalid);
        }

        var row = await context.Set<MonthlyBudgetsRow>()
            .AsNoTracking()
            .Where(row => row.Month == cycle)
            .Select(row => new MonthlyBudgetSummary(
                row.Month, row.LimitUsd, row.ReservedUsd, row.SpentUsd, row.Revision))
            .SingleOrDefaultAsync(cancellationToken);
        return Result<MonthlyBudgetSummary>.Success(row ?? new(cycle, null, 0, 0, 0));
    }

    internal static async Task<Result<Unit>> ChangeLifetimeAsync(
        this GovernanceDbContext context,
        BudgetLimitRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        // PostgreSQL rechecks the predicate after a concurrent reservation releases the row lock.
        var changed = await context.Set<BudgetAccountsRow>()
            .Where(row => row.LimitUsd == request.ExpectedLimitUsd &&
                row.SpentUsd + row.ReservedUsd <= request.LimitUsd)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.LimitUsd, request.LimitUsd), cancellationToken);
        if (changed != 1)
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }

        context.Audit(actor, "budget.limit.updated", context.AccountId);
        return await context.CommitAsync(transaction, cancellationToken);
    }

    internal static async Task<Result<Unit>> ChangeMonthlyAsync(
        this GovernanceDbContext context,
        MonthlyBudgetLimit request,
        string actor,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!BudgetPolicy.ValidMonthlyLimit(request.Month, today, request.ExpectedRevision, request.LimitUsd))
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        if (!await context.LockLifetimeBudgetAsync(cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.Missing);
        }

        if (!await StageMonthlyAsync(context, request, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }

        context.Audit(actor, "budget.monthly.updated", context.AccountId);
        return await context.CommitAsync(transaction, cancellationToken, "monthly_budgets_pkey");
    }

    private static async Task<bool> StageMonthlyAsync(
        GovernanceDbContext context,
        MonthlyBudgetLimit request,
        CancellationToken cancellationToken)
    {
        var row = await context.Set<MonthlyBudgetsRow>()
            .SingleOrDefaultAsync(row => row.Month == request.Month, cancellationToken);
        if (row is null && request.ExpectedRevision == 0)
        {
            context.Add(new MonthlyBudgetsRow
            {
                Org = context.Scope.OrganizationId,
                Account = context.AccountId,
                Kind = context.AccountKind,
                Month = request.Month,
                LimitUsd = request.LimitUsd
            });
            return true;
        }

        if (row is null || !BudgetPolicy.CoversUsage(request.LimitUsd, row.SpentUsd, row.ReservedUsd))
        {
            return false;
        }

        var revision = GovernanceRules.Advance(row.Revision, request.ExpectedRevision);
        if (!revision.IsSuccess)
        {
            return false;
        }

        row.Revision = revision.Value;
        row.LimitUsd = request.LimitUsd;
        return true;
    }
}
