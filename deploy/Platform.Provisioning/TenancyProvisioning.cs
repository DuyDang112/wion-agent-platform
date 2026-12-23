using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.Platform.Provisioning;

internal sealed class TenancyProvisioning(ProjectScope scope)
{
    internal async Task InitializeAsync(
        NpgsqlDataSource admin,
        IReadOnlyDictionary<string, string> tokens,
        CancellationToken cancellationToken)
    {
        await using var connection = await admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await RegisterWorkerPoolsAsync(connection, transaction, tokens, cancellationToken);
        await InitializeDirectoryAsync(connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task RegisterWorkerPoolsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyDictionary<string, string> tokens,
        CancellationToken cancellationToken)
    {
        foreach (var (pool, token) in tokens)
        {
            var hash = ExecutionEnvironment.HashToken(token);
            await using var insert = new NpgsqlCommand("""
                INSERT INTO execution.worker_pool_templates(pool,token_hash)
                VALUES(@pool,@hash) ON CONFLICT DO NOTHING
                """, connection, transaction);
            insert.Parameters.AddWithValue("pool", pool);
            insert.Parameters.AddWithValue("hash", hash);
            await insert.ExecuteNonQueryAsync(cancellationToken);

            await using var check = new NpgsqlCommand("""
                SELECT token_hash FROM execution.worker_pool_templates WHERE pool=@pool
                """, connection, transaction);
            check.Parameters.AddWithValue("pool", pool);
            if ((string?)await check.ExecuteScalarAsync(cancellationToken) != hash)
            {
                throw new InvalidOperationException("Worker pool credential rotation requires explicit migration.");
            }
        }
    }

    private async Task InitializeDirectoryAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync("""
            INSERT INTO control.organizations(org,name) VALUES(@org,'Demo organization') ON CONFLICT DO NOTHING
            """);
        await ExecuteAsync("""
            INSERT INTO control.project_directory(org,project,name)
            VALUES(@org,@project,'Demo project') ON CONFLICT DO NOTHING
            """);
        // The receipt preserves operator membership revocations across job retries.
        var receipt = await ExecuteAsync("""
            INSERT INTO control.bootstrap_receipts(org,project) VALUES(@org,@project) ON CONFLICT DO NOTHING
            """);
        if (receipt != 1)
        {
            return;
        }

        var local = Environment.GetEnvironmentVariable("WION_BOOTSTRAP_LOCAL_MEMBERS") == "true";
        var admin = local ? "local:platform-admin" : Environment.GetEnvironmentVariable("WION_BOOTSTRAP_ADMIN_SUBJECT");
        if (admin is not { Length: > 0 and <= 256 })
        {
            throw new InvalidOperationException("Configure bootstrap administrator subject.");
        }

        await ExecuteAsync("""
            INSERT INTO control.org_members(org,subject,role) VALUES(@org,@subject,'admin') ON CONFLICT DO NOTHING
            """, ("subject", admin));
        if (local)
        {
            foreach (var role in new[] { "reader", "editor", "publisher", "operator" })
            {
                await ExecuteAsync("""
                    INSERT INTO control.project_members(org,project,subject,role)
                    VALUES(@org,@project,@subject,@role) ON CONFLICT DO NOTHING
                    """, ("subject", "local:" + role), ("role", role));
            }
        }

        async Task<int> ExecuteAsync(
            string sql,
            params (string Name, object Value)[] parameters)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue("org", scope.OrganizationId);
            command.Parameters.AddWithValue("project", scope.ProjectId);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
