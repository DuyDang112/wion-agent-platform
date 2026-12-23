using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using WionAgent.Database.Migrations;
using WionAgent.Persistence.PostgreSql;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.Persistence.IntegrationTests.P1PlatformFixture;

namespace WionAgent.Persistence.IntegrationTests;

[Collection(P1PlatformCollection.Name)]
public sealed class P1MigrationTests(PlatformTestPostgres postgres)
{
    [ControlP1Fact]
    [Trait("Phase", "P1")]
    public async Task Migrate_EmptyDatabase_ProvisionsBothPlanes()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await database.MigrateAsync(ct);
        await database.VerifyAsync(ct);
        await SeedPublishedAsync(database, ct);
        await SeedDraftAsync(database, A1, "fresh", ct);

        await using var control = ScopedPostgresConnection.CreateDataSource(database.Control);
        await using var runtime = ScopedPostgresConnection.CreateDataSource(database.Runtime);
        await AssertNonOwnerAsync(control, "wion_control", ct);
        await AssertNonOwnerAsync(runtime, "wion_runtime", ct);
        await using var writer = await ControlWriteDbContext.OpenAsync(control, A1, ct);
        Assert.Equal(DraftId, (await writer.Drafts.SingleAsync(ct)).Id);

        var reader = new PublishedCatalog(runtime, new PublishedSnapshotCache());
        var result = await reader.ReadAsync(A1, BootstrapProviderProfiles.MockDeploymentId, ct);
        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(BootstrapProviderProfiles.MockDeploymentId, result.Value.Manifest.DeploymentId);
    }

    [ControlP1Fact]
    [Trait("Phase", "P1")]
    [Trait("Phase", "P7")]
    public async Task Upgrade_PopulatedBaseline_PreservesBothPlanes()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await InstallPreviousVersionAsync(database, ct);
        await SeedPublishedAsync(database, ct);
        await SeedDraftAsync(database, A1, "upgrade", ct);
        await SeedInFlightRunAsync(database, ct);

        var before = await ReadPreservedRowsAsync(database, ct);
        await using var runtime = ScopedPostgresConnection.CreateDataSource(database.Runtime);
        Assert.False(await PlatformSchema.IsCompatibleAsync(runtime, ct));

        await database.MigrateAsync(ct);
        await database.VerifyAsync(ct);

        Assert.Equal(before, await ReadPreservedRowsAsync(database, ct));
        Assert.True(await PlatformSchema.IsCompatibleAsync(runtime, ct));
        var reader = new PublishedCatalog(runtime, new PublishedSnapshotCache());
        var snapshot = await reader.ReadAsync(A1, BootstrapProviderProfiles.MockDeploymentId, ct);
        Assert.True(snapshot.IsSuccess, snapshot.Error?.Code);
        await using var scoped = await ScopedPostgresConnection.OpenAsync(runtime, A1, ct);
        await using var pending = new NpgsqlCommand("""
            SELECT o.state FROM execution.outbox o JOIN execution.runs r USING(org,project,run_id)
            WHERE o.sequence_no=0 AND r.status='running'
            """, scoped);
        Assert.Equal("sent", await pending.ExecuteScalarAsync(ct));
    }

    [ControlP1Fact]
    [Trait("Phase", "P1")]
    public async Task Migrate_SecondRun_MakesNoChanges()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await database.MigrateAsync(ct);
        var before = await FingerprintAsync(database, ct);

        await database.MigrateAsync(ct);
        await database.VerifyAsync(ct);

        Assert.Equal(before, await FingerprintAsync(database, ct));
    }

    private static async Task InstallPreviousVersionAsync(
        PlatformTestDatabase database,
        CancellationToken ct)
    {
        await using var model = new PlatformDesignTimeDbContextFactory().CreateDbContext([]);
        var script = model.GetService<IMigrator>()
            .GenerateScript("0", PlatformSchema.BaselineMigration, MigrationsSqlGenerationOptions.NoTransactions);
        await using var owner = new NpgsqlConnection(database.Owner);
        await owner.OpenAsync(ct);
        await using var tx = await owner.BeginTransactionAsync(ct);
        await using var migration = new NpgsqlCommand("SET LOCAL search_path = pg_catalog;\n" + script, owner, tx);
        await migration.ExecuteNonQueryAsync(ct);
        await using var grant = new NpgsqlCommand("""
            GRANT SELECT ON public."__EFMigrationsHistory" TO wion_control, wion_runtime
            """, owner, tx);
        await grant.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task<string[]> ReadPreservedRowsAsync(
        PlatformTestDatabase database,
        CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT jsonb_build_array(id, revision, encode(convert_to(body, 'UTF8'), 'hex'))::text
            FROM control.drafts
            UNION ALL
            SELECT jsonb_build_array(deployment_id, digest, encode(convert_to(canonical_json, 'UTF8'), 'hex'))::text
            FROM execution.deployments
            UNION ALL
            SELECT jsonb_build_array(version_id, digest, encode(convert_to(canonical_json, 'UTF8'), 'hex'))::text
            FROM execution.published_versions
            UNION ALL SELECT to_jsonb(r)::text FROM execution.runs r
            UNION ALL SELECT to_jsonb(o)::text FROM execution.outbox o
            UNION ALL SELECT to_jsonb(c)::text FROM execution.model_calls c
            UNION ALL SELECT to_jsonb(l)::text FROM execution.usage_ledger l
            UNION ALL SELECT to_jsonb(m)::text FROM execution.monthly_budgets m
            ORDER BY 1
            """, connection);
        await using var rows = await command.ExecuteReaderAsync(ct);
        var records = new List<string>();
        while (await rows.ReadAsync(ct))
        {
            records.Add(rows.GetString(0));
        }

        Assert.Contains(records, record => record.Contains("\"event_type\": \"reserve\"", StringComparison.Ordinal));
        Assert.Contains(records, record => record.Contains("\"kind\": \"start\"", StringComparison.Ordinal));
        return records.ToArray();
    }

    private static async Task SeedInFlightRunAsync(
        PlatformTestDatabase database,
        CancellationToken ct)
    {
        await using var owner = new NpgsqlConnection(database.Owner);
        await owner.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            INSERT INTO execution.runs(org,project,run_id,deployment_id,manifest_digest,
                admission_fingerprint,status,budget_limit,start_json)
            SELECT org,project,@run,deployment_id,digest,'upgrade-fixture','running',1,'{}'
            FROM execution.deployments WHERE (org,project,deployment_id)=(@org,@project,@deployment);
            INSERT INTO execution.outbox(org,project,run_id,command_id,kind,sequence_no,state)
            VALUES(@org,@project,@run,@command,'start',0,'sent');
            INSERT INTO execution.model_calls(org,project,run_id,call_id,invocation_id,fingerprint,fence,
                price_version,quote_json,state,accounting,reserved_usd,created_at,dispatch_attempt)
            SELECT org,project,@run,@call,@call,'upgrade-fixture',@call,
                (canonical_json::jsonb->>'PriceVersionId')::uuid,'{}','Dispatching','reserved',
                0.004,'2025-02-28 23:59:59+00',1
            FROM execution.deployments WHERE (org,project,deployment_id)=(@org,@project,@deployment);
            INSERT INTO execution.usage_ledger(org,project,run_id,call_id,event_type,reserved_delta,
                spent_delta,price_version,created_at)
            SELECT org,project,run_id,call_id,'reserve',reserved_usd,0,price_version,created_at
            FROM execution.model_calls WHERE (org,project,run_id,call_id)=(@org,@project,@run,@call);
            """, owner);
        command.Parameters.AddWithValue("org", A1.OrganizationId);
        command.Parameters.AddWithValue("project", A1.ProjectId);
        command.Parameters.AddWithValue("deployment", BootstrapProviderProfiles.MockDeploymentId);
        command.Parameters.AddWithValue("run", Guid.NewGuid());
        command.Parameters.AddWithValue("call", Guid.NewGuid());
        command.Parameters.AddWithValue("command", Guid.NewGuid());
        Assert.Equal(4, await command.ExecuteNonQueryAsync(ct));
    }

    private static async Task<string[]> FingerprintAsync(
        PlatformTestDatabase database,
        CancellationToken ct)
    {
        var path = Path.Combine(
            PlatformTestPostgres.Root,
            "src/Persistence/Database.Migrations/Sql/SchemaContract.sql");
        var sql = await File.ReadAllTextAsync(path, ct);
        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var searchPath = new NpgsqlCommand("SET LOCAL search_path=pg_catalog", connection, tx);
        await searchPath.ExecuteNonQueryAsync(ct);

        var result = new List<string>();
        await using var history = new NpgsqlCommand("""
            SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"
            """, connection, tx);
        await ReadPairsAsync(history, result, ct);
        Assert.Equal(2, result.Count);

        await using var fingerprint = new NpgsqlCommand(sql, connection, tx);
        await ReadPairsAsync(fingerprint, result, ct);
        Assert.Contains(result, entry => entry.StartsWith("policies|", StringComparison.Ordinal));
        return result.Order(StringComparer.Ordinal).ToArray();
    }

    private static async Task ReadPairsAsync(
        NpgsqlCommand command,
        List<string> result,
        CancellationToken ct)
    {
        await using var rows = await command.ExecuteReaderAsync(ct);
        while (await rows.ReadAsync(ct))
        {
            result.Add($"{rows.GetString(0)}|{rows.GetString(1)}");
        }
    }

    private static async Task AssertNonOwnerAsync(
        NpgsqlDataSource source,
        string role,
        CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT current_user, NOT rolsuper AND NOT rolbypassrls AND
                NOT has_database_privilege(current_user, current_database(), 'CREATE')
            FROM pg_roles WHERE rolname = current_user
            """, connection);
        await using var row = await command.ExecuteReaderAsync(ct);
        Assert.True(await row.ReadAsync(ct));
        Assert.Equal(role, row.GetString(0));
        Assert.True(row.GetBoolean(1));
    }
}
