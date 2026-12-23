using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.Execution.Tests.Infrastructure;

internal sealed class StepTransactionFault(
    NpgsqlDataSource db,
    ExecutionScope scope,
    string name,
    string table) : IAsyncDisposable
{
    internal static async Task<StepTransactionFault> InstallAsync(
        NpgsqlDataSource db,
        ExecutionScope scope,
        bool failPreparation)
    {
        var name = $"step_fault_{Guid.NewGuid():N}";
        var table = failPreparation ? "step_executions" : "runs";
        var transition = failPreparation ? "INSERT" : "UPDATE OF dynamic_next";

        // Trigger after the prepare insert or the final update following artifact and receipt writes.
        await using var connection = await Db.OpenAsync(db, scope.Project, default);
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand($"""
            CREATE FUNCTION execution.{name}() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'injected step transaction fault';
            END;
            $$;
            CREATE TRIGGER {name} AFTER {transition} ON execution.{table} FOR EACH ROW
            WHEN (NEW.run_id = '{scope.RunId:D}'::uuid) EXECUTE FUNCTION execution.{name}();
            """, connection, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();

        return new(db, scope, name, table);
    }

    public async ValueTask DisposeAsync()
    {
        await using var connection = await Db.OpenAsync(db, scope.Project, default);
        await using var command = new NpgsqlCommand($"""
            DROP TRIGGER {name} ON execution.{table};
            DROP FUNCTION execution.{name}();
            """, connection);
        await command.ExecuteNonQueryAsync();
    }
}
