using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

public sealed record ProjectBudgetSummary(decimal LimitUsd, decimal ReservedUsd, decimal SpentUsd, bool Blocked);
public sealed record UsageLedgerEntry(Guid CallId, string EventType, decimal ReservedDelta, decimal SpentDelta,
    Guid PriceVersion, DateTimeOffset CreatedAt);

internal static class FinOpsEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var g = v1.MapGroup("/finops").WithTags("FinOps").RequireAuthorization(Access.Read);
        g.MapGet("/budget", async (ControlDatabase db, CancellationToken ct) =>
        {
            var row = await db.ReadAsync((ctx, token) => ctx.ProjectBudget()
                .Select(r => new ProjectBudgetSummary(r.LimitUsd, r.ReservedUsd, r.SpentUsd, r.Blocked))
                .SingleOrDefaultAsync(token), ct);
            return row is null ? ApiResults.Missing() : Results.Ok(row);
        }).Produces<ProjectBudgetSummary>();
        g.MapGet("/runs/{run:guid}/ledger", async (Guid run, int? offset, int? limit, ControlDatabase db, CancellationToken ct) =>
        {
            if (offset is < 0 or > 10000 || limit is < 1 or > 100) return ApiResults.Invalid();
            var rows = await db.ReadAsync((ctx, token) => ctx.Scoped<UsageRow>().Where(r => r.RunId == run)
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.CallId).ThenBy(r => r.EventType)
                .Skip(offset ?? 0).Take(limit ?? 50)
                .Select(r => new UsageLedgerEntry(r.CallId, r.EventType, r.ReservedDelta, r.SpentDelta, r.PriceVersion, r.CreatedAt))
                .ToListAsync(token), ct);
            return Results.Ok(rows);
        }).Produces<UsageLedgerEntry[]>();
    }
}
