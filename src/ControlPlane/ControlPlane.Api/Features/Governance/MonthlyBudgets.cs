using Npgsql;
using NpgsqlTypes;

namespace WionAgent.ControlPlane.Api;

internal sealed class MonthlyBudgets(ControlConnectionPool pool)
{
    internal async Task<IResult> ReadAsync(Guid org, Guid project, DateOnly? month, CancellationToken ct)
    {
        var cycle = month ?? CurrentMonth();
        if (cycle.Day != 1) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT limit_usd,reserved_usd,spent_usd,revision FROM execution.monthly_budgets
            WHERE org=@org AND kind=@kind AND account=@account AND month=@month
            """, Args(org, project, cycle));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return Results.Ok(await r.ReadAsync(ct)
            ? new MonthlyBudgetSummary(cycle, r.IsDBNull(0) ? null : r.GetDecimal(0), r.GetDecimal(1), r.GetDecimal(2), r.GetInt64(3))
            : new MonthlyBudgetSummary(cycle, null, 0, 0, 0));
    }

    internal async Task<IResult> ListProjectCostsAsync(Guid org, DateOnly? month, int? offset, int? limit, CancellationToken ct)
    {
        var cycle = month ?? CurrentMonth();
        if (cycle.Day != 1 || !DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, Guid.Empty, ct);
        await using var cmd = DirectorySql.Command(c, null, "SELECT * FROM control.monthly_project_costs(@org,@month,@offset,@limit)",
            ("org", org), ("month", cycle), ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<MonthlyProjectCost> rows = [];
        while (await r.ReadAsync(ct))
            rows.Add(new(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4), r.GetInt64(5)));
        return Results.Ok(rows);
    }

    private static DateOnly CurrentMonth()
    {
        var now = DateTime.UtcNow;
        return new DateOnly(now.Year, now.Month, 1);
    }

    internal async Task<IResult> SetAsync(Guid org, Guid project, MonthlyBudgetLimit request, string actor, CancellationToken ct)
    {
        var now = DateOnly.FromDateTime(DateTime.UtcNow);
        if (request.Month.Day != 1 || request.Month < now.AddDays(1 - now.Day) ||
            request.Month > now.AddMonths(24) || request.ExpectedRevision is < 0 or long.MaxValue ||
            request.LimitUsd is { } amount && !DirectorySql.ValidBudget(amount)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, project, actor, ct)) return ApiResults.Error("admin_required", 403);
        // Lifetime budget lock precedes monthly row in model accounting. Take same lock order here.
        var args = Args(org, project, request.Month);
        await using (var gate = DirectorySql.Command(c, tx, "SELECT account FROM execution.budget_accounts WHERE org=@org AND kind=@kind AND account=@account FOR UPDATE", args))
            if (await gate.ExecuteScalarAsync(ct) is null) return ApiResults.Missing();
        var sql = request.ExpectedRevision == 0
            ? "INSERT INTO execution.monthly_budgets(org,kind,account,month,limit_usd) VALUES(@org,@kind,@account,@month,@limit) ON CONFLICT DO NOTHING"
            : """
              UPDATE execution.monthly_budgets SET revision=revision+1,limit_usd=@limit
              WHERE org=@org AND kind=@kind AND account=@account AND month=@month AND revision=@revision
                AND (@limit IS NULL OR reserved_usd+spent_usd<=@limit)
              """;
        await using var cmd = DirectorySql.Command(c, tx, sql, args);
        cmd.Parameters.Add("limit", NpgsqlDbType.Numeric).Value = (object?)request.LimitUsd ?? DBNull.Value;
        cmd.Parameters.AddWithValue("revision", request.ExpectedRevision);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return ApiResults.Conflict();
        await DirectorySql.AuditAsync(c, tx, org, project, actor, "budget.monthly.updated", project == Guid.Empty ? org : project, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static (string, object)[] Args(Guid org, Guid project, DateOnly cycle) =>
        [("org", org), ("kind", project == Guid.Empty ? "org" : "project"), ("account", project == Guid.Empty ? org : project), ("month", cycle)];
}
