using Npgsql;
using WionAgent.Runtime.Abstractions;
namespace WionAgent.Runtime.Infrastructure;

internal static class HierarchicalBudget
{
    // Caller locks run before org then project. All callers preserve this lock order.
    internal static async Task<bool> ReserveAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope s, decimal cost, CancellationToken ct)
    {
        foreach (var (kind, id) in new[] { ("org", s.Project.OrganizationId), ("project", s.Project.ProjectId) })
        {
            await using var cmd = Db.Command(c, tx, s, """
                UPDATE execution.budget_accounts SET reserved_usd=reserved_usd+@cost
                WHERE org=@org AND kind=@kind AND account=@account AND NOT blocked
                AND spent_usd+reserved_usd+@cost<=limit_usd
                """, ("kind", kind), ("account", id), ("cost", cost));
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) return false;
        }
        return true;
    }
    internal static async Task SettleAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope s, decimal release, decimal actual, bool block, CancellationToken ct)
    {
        foreach (var (kind, id) in new[] { ("org", s.Project.OrganizationId), ("project", s.Project.ProjectId) })
        {
            await using var cmd = Db.Command(c, tx, s, """
                UPDATE execution.budget_accounts SET reserved_usd=reserved_usd-@release,spent_usd=spent_usd+@actual,
                blocked=blocked OR @block
                WHERE org=@org AND kind=@kind AND account=@account
                """, ("kind", kind), ("account", id), ("release", release), ("actual", actual), ("block", block));
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InvalidOperationException("Missing hierarchical budget.");
        }
    }
    internal static async Task LedgerAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope s, Guid call, Guid price,
        string operation, decimal reserveDelta, decimal spentDelta, string? evidence, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, s, """
            INSERT INTO execution.usage_ledger(org,project,run_id,call_id,event_type,reserved_delta,spent_delta,price_version,evidence)
            VALUES(@org,@project,@run,@call,@event,@reserved,@spent,@price,NULLIF(@evidence,''))
            """, ("call", call), ("event", operation), ("reserved", reserveDelta), ("spent", spentDelta), ("price", price), ("evidence", evidence ?? ""));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
