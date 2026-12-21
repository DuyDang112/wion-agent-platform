using Npgsql;

namespace WionAgent.Persistence.PostgreSql.Transactions;

public static class PostgresTransactionRunner
{
    /// <summary>Commits a database-only operation when its scoped command succeeds.</summary>
    public static async Task<bool> RunAsync(NpgsqlConnection connection,
        Func<NpgsqlTransaction, CancellationToken, Task<bool>> operation, CancellationToken ct)
    {
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await operation(transaction, ct))
            return false;
        await transaction.CommitAsync(ct);
        return true;
    }
}
