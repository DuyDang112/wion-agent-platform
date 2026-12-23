using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using WionAgent.Persistence.PostgreSql;

namespace WionAgent.Database.Migrations;

internal sealed class MigrationRunner(NpgsqlConnection connection)
{
    // A transaction-level lock is held until every verification and history write has committed.
    private const string AcquireLock = "SELECT pg_catalog.pg_try_advisory_xact_lock(2186996423054129161);";
    private const string GrantReadiness = """GRANT SELECT ON public."__EFMigrationsHistory" TO wion_control, wion_runtime;""";

    internal async Task RunAsync(MigrationRequest request, CancellationToken ct)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using var context = new PlatformDbContext(PlatformDbContext.CreateOptions(connection));
        var history = context.GetService<IHistoryRepository>();
        var assembly = context.GetService<IMigrationsAssembly>();
        var migrations = assembly.Migrations.Select(pair =>
            assembly.CreateMigration(pair.Value, context.Database.ProviderName!)).ToArray();

        // Every forward migration must add its reviewed post-migration contract to this list.
        SchemaContract[] contracts = [SchemaContractVerifier.Baseline, SchemaContractVerifier.ParallelActivations];
        if (migrations.Length != contracts.Length || Id(migrations[0]) != PlatformSchema.BaselineMigration
            || context.Database.HasPendingModelChanges())
            throw new MigrationRejectedException("The migration chain, EF model and reviewed schema contracts disagree.");

        await ExecuteAsync(transaction, """
            SET LOCAL search_path = pg_catalog;
            SET LOCAL lock_timeout = '5s';
            SET LOCAL statement_timeout = '30s';
            """, ct);
        if (request.Mode == MigrationMode.Verify)
            await ExecuteAsync(transaction, "SET TRANSACTION READ ONLY;", ct);
        if (await ScalarAsync(transaction, AcquireLock, ct) is not true)
            throw new MigrationRejectedException("Another platform migration operation holds the database lock.");
        await VerifyTargetAsync(transaction, request.Database, ct);

        var schema = await SchemaContractVerifier.ReadAsync(connection, transaction, ct);
        var location = await ScalarAsync(transaction, """
            SELECT CASE WHEN to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN 'managed'
                        WHEN to_regnamespace('control') IS NOT NULL OR to_regnamespace('execution') IS NOT NULL THEN 'legacy'
                        ELSE 'empty' END;
            """, ct);

        var applied = 0;
        if (location is "managed")
        {
            if (!contracts.Any(schema.Matches))
                schema.Require(contracts[^1]); // Diagnose the structural differences before reading history.
            applied = await VerifyHistoryAsync(transaction, migrations, ct);
            schema.Require(contracts[applied - 1]);
            if (request.ExpectLegacy && request.Mode != MigrationMode.Adopt)
                throw new MigrationRejectedException("Managed history exists. Verify using the managed schema contract.");
        }
        else if (location is "legacy")
        {
            schema.Require(SchemaContractVerifier.Legacy);
            if (!request.ExpectLegacy)
                throw new MigrationRejectedException("Known legacy schema requires explicit adoption before migration.");
        }
        else
        {
            schema.Require(SchemaContractVerifier.Empty);
            if (request.Mode != MigrationMode.Migrate)
                throw new MigrationRejectedException("The platform database is empty.");
        }

        if (location is not "empty")
            await SchemaContractVerifier.VerifyReferenceDataAsync(connection, transaction, fresh: false,
                verifyPublishedContent: request.ExpectLegacy, ct);

        if (request.Mode == MigrationMode.Verify)
        {
            if (!request.ExpectLegacy && applied != migrations.Length)
                throw new MigrationRejectedException("The database is behind the requested managed schema version.");
        }
        else if (request.Mode == MigrationMode.Adopt)
        {
            if (applied > 1)
                throw new MigrationRejectedException("The database has already advanced past the adoption baseline.");
            if (applied == 0)
            {
                await CreateHistoryAsync(transaction, history, ct);
                await RecordHistoryAsync(transaction, history, migrations[0], ct);
                await VerifyAppliedAsync(transaction, contracts[0], migrations, 1, ct);
            }
        }
        else
        {
            if (applied == 0)
                await CreateHistoryAsync(transaction, history, ct);
            var generator = context.GetService<IMigrationsSqlGenerator>();
            for (var index = applied; index < migrations.Length; index++)
            {
                var migration = migrations[index];
                foreach (var operation in generator.Generate(migration.UpOperations, migration.TargetModel))
                {
                    if (operation.TransactionSuppressed)
                        throw new MigrationRejectedException("A migration operation requires an unsupported nontransactional change.");
                    await ExecuteAsync(transaction, operation.CommandText, ct);
                }
                await SchemaContractVerifier.VerifyReferenceDataAsync(connection, transaction, fresh: index == 0,
                    verifyPublishedContent: false, ct);
                await RecordHistoryAsync(transaction, history, migration, ct);
                await VerifyAppliedAsync(transaction, contracts[index], migrations, index + 1, ct);
            }
        }
        await transaction.CommitAsync(ct);
    }

    private async Task VerifyTargetAsync(NpgsqlTransaction tx, string database, CancellationToken ct)
    {
        const string sql = """
            SELECT current_database() = @database
                AND current_setting('server_version_num')::int BETWEEN 170000 AND 179999
                AND current_user NOT IN ('wion_runtime', 'wion_control')
                AND has_database_privilege(current_user, current_database(), 'CREATE')
                AND EXISTS (SELECT FROM pg_roles WHERE rolname = current_user AND (rolsuper OR rolbypassrls));
            """;
        await using var command = new NpgsqlCommand(sql, connection, tx);
        command.Parameters.AddWithValue("database", database);
        if (await command.ExecuteScalarAsync(ct) is not true)
            throw new MigrationRejectedException("Target database, PostgreSQL major version or migration-owner privileges differ.");
    }

    private async Task VerifyAppliedAsync(NpgsqlTransaction tx, SchemaContract contract,
        Migration[] migrations, int count, CancellationToken ct)
    {
        var schema = await SchemaContractVerifier.ReadAsync(connection, tx, ct);
        schema.Require(contract);
        if (await VerifyHistoryAsync(tx, migrations, ct) != count)
            throw new MigrationRejectedException("The migration history did not reach the expected version.");
    }

    private async Task<int> VerifyHistoryAsync(NpgsqlTransaction tx, Migration[] migrations, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";""",
            connection, tx);
        await using var rows = await command.ExecuteReaderAsync(ct);
        var index = 0;
        while (await rows.ReadAsync(ct))
        {
            if (index >= migrations.Length || rows.GetString(0) != Id(migrations[index])
                || rows.GetString(1) != ProductVersion(migrations[index]))
                throw new MigrationRejectedException("Unknown or inconsistent platform migration history.");
            index++;
        }
        if (index == 0)
            throw new MigrationRejectedException("Platform migration history exists without a known migration.");
        return index;
    }

    private async Task CreateHistoryAsync(NpgsqlTransaction tx, IHistoryRepository history, CancellationToken ct)
    {
        await ExecuteAsync(tx, history.GetCreateScript(), ct);
        await ExecuteAsync(tx, GrantReadiness, ct);
    }

    private Task RecordHistoryAsync(NpgsqlTransaction tx, IHistoryRepository history, Migration migration, CancellationToken ct) =>
        ExecuteAsync(tx, history.GetInsertScript(new HistoryRow(Id(migration), ProductVersion(migration))), ct);

    private static string Id(Migration migration) =>
        ((MigrationAttribute)Attribute.GetCustomAttribute(migration.GetType(), typeof(MigrationAttribute))!).Id;

    private static string ProductVersion(Migration migration) =>
        migration.TargetModel.GetProductVersion() ?? throw new InvalidOperationException("Migration designer has no EF product version.");

    private async Task ExecuteAsync(NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection, tx);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<object?> ScalarAsync(NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection, tx);
        return await command.ExecuteScalarAsync(ct);
    }
}
