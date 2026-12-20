using Npgsql;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Infrastructure;

internal sealed record ProjectExecutionPolicy(bool AdmissionsEnabled, bool Mock, bool OpenAi, bool Mutations, decimal MaxRunBudget, int MaxActive, bool Anthropic, bool Local)
{
    internal bool Allows(string provider) => provider switch { "mock" => Mock, "openai" => OpenAi, "anthropic" => Anthropic, "local" => Local, _ => false };

    // Acquire before locking runs or reserving budgets. Admission takes exclusive lock to serialize count + insert.
    internal static async Task<ProjectExecutionPolicy?> ReadAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, bool exclusive, CancellationToken ct)
    {
        await using (var gate = Db.Command(c, tx, scope, Guid.Empty,
            (exclusive ? "SELECT pg_advisory_xact_lock(" : "SELECT pg_advisory_xact_lock_shared(") +
            "hashtextextended(@org::text || ':' || @project::text, 1810))"))
            await gate.ExecuteNonQueryAsync(ct);
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT admissions_enabled,allow_mock,allow_openai,allow_mutations,max_run_budget_usd,max_active_runs,allow_anthropic,allow_local
            FROM execution.project_settings WHERE org=@org AND project=@project
            """);
        await using var row = await cmd.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct) ? new(row.GetBoolean(0), row.GetBoolean(1), row.GetBoolean(2), row.GetBoolean(3), row.GetDecimal(4), row.GetInt32(5), row.GetBoolean(6), row.GetBoolean(7)) : null;
    }
}
