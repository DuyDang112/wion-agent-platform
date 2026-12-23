using System.Security.Cryptography;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Persistence.IntegrationTests;

public sealed class PlatformMigrationTests
{
    [PostgresFact]
    public async Task AdoptionRejectsDriftAndLockContentionAndPreservesPublishedBytes()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = deadline.Token;
        await using var database = await TestDatabase.CreateAsync(ct);
        var historyExists = """SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL""";

        var fresh = await MigrationProcess.RunAsync(database.Owner, ct, "migrate", "--database", database.Name);
        Assert.True(fresh.ExitCode == 0, fresh.Error);
        // Simulate the verified pre-EF shape in this disposable database.
        await database.ExecuteAsync("""
            DROP TABLE execution.parallel_activations;
            DROP TABLE public."__EFMigrationsHistory";
            """, ct);

        await database.ExecuteAsync("""
            INSERT INTO execution.published_versions(org, project, version_id, kind, digest, canonical_json)
            SELECT '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002',
                   '00000000-0000-0000-0000-000000000003', 'agent',
                   encode(sha256(convert_to(body, 'UTF8')), 'hex'), body
            FROM (VALUES ('{ "fixture": true }')) AS f(body);
            """, ct);
        const string digestQuery = "SELECT digest || ':' || encode(sha256(convert_to(canonical_json, 'UTF8')), 'hex') FROM execution.published_versions";
        var before = Assert.IsType<string>(await database.ExecuteAsync(digestQuery, ct));

        var migrate = await MigrationProcess.RunAsync(database.Owner, ct, "migrate", "--database", database.Name);
        Assert.NotEqual(0, migrate.ExitCode);
        Assert.Contains("requires explicit adoption", migrate.Error);
        Assert.Equal(false, await database.ExecuteAsync(historyExists, ct));

        var adopt = new[] { "adopt-baseline", "--database", database.Name, "--expected", "legacy-001-008", "--confirm" };
        await database.ExecuteAsync("ALTER TABLE execution.runs NO FORCE ROW LEVEL SECURITY", ct);
        var drift = await MigrationProcess.RunAsync(database.Owner, ct, adopt);
        Assert.NotEqual(0, drift.ExitCode);
        Assert.Contains("relations", drift.Error);
        Assert.Equal(false, await database.ExecuteAsync(historyExists, ct));
        await database.ExecuteAsync("ALTER TABLE execution.runs FORCE ROW LEVEL SECURITY", ct);

        await using (var connection = new NpgsqlConnection(database.Owner))
        {
            await connection.OpenAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using var hold = new NpgsqlCommand("SELECT pg_advisory_xact_lock(2186996423054129161)", connection, transaction);
            await hold.ExecuteNonQueryAsync(ct);
            var competing = await MigrationProcess.RunAsync(database.Owner, ct, adopt);
            Assert.NotEqual(0, competing.ExitCode);
            Assert.Contains("holds the database lock", competing.Error);
            Assert.Equal(false, await database.ExecuteAsync(historyExists, ct));
            await transaction.RollbackAsync(ct);
        }

        await PreserveEncryptedRowsAsync(database, async () =>
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var accepted = await MigrationProcess.RunAsync(database.Owner, ct, adopt);
                Assert.True(accepted.ExitCode == 0, accepted.Error);
            }
        }, ct);
        Assert.Equal(before, await database.ExecuteAsync(digestQuery, ct));
        Assert.Equal(1L, await database.ExecuteAsync("""SELECT count(*) FROM public."__EFMigrationsHistory" """, ct));

        await using var runtime = NpgsqlDataSource.Create(database.Runtime);
        Assert.False(await PlatformSchema.IsCompatibleAsync(runtime, ct));
        var upgraded = await MigrationProcess.RunAsync(database.Owner, ct, "migrate", "--database", database.Name);
        Assert.True(upgraded.ExitCode == 0, upgraded.Error);
        Assert.True(await PlatformSchema.IsCompatibleAsync(runtime, ct));
        Assert.Equal(before, await database.ExecuteAsync(digestQuery, ct));
        Assert.Equal(2L, await database.ExecuteAsync("""SELECT count(*) FROM public."__EFMigrationsHistory" """, ct));
        Assert.Equal(false, await database.ExecuteAsync("""
            SELECT has_table_privilege('wion_runtime', 'execution.parallel_activations', 'UPDATE, DELETE')
            """, ct));
        await using var appConnection = await runtime.OpenConnectionAsync(ct);
        await using var forbidden = new NpgsqlCommand("""DELETE FROM public."__EFMigrationsHistory" """, appConnection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => forbidden.ExecuteNonQueryAsync(ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        await database.ExecuteAsync("""
            UPDATE public."__EFMigrationsHistory" SET "MigrationId" = 'unknown'
            WHERE "MigrationId" = '20261221081947_InitialPlatformBaseline'
            """, ct);
        Assert.False(await PlatformSchema.IsCompatibleAsync(runtime, ct));
        var unknown = await MigrationProcess.RunAsync(database.Owner, ct, "migrate", "--database", database.Name);
        Assert.NotEqual(0, unknown.ExitCode);
        Assert.Contains("Unknown or inconsistent", unknown.Error);
    }

    private static async Task PreserveEncryptedRowsAsync(TestDatabase database, Func<Task> adopt, CancellationToken ct)
    {
        const string json = """{"fixture":true}""";
        const string secret = "synthetic-adoption-credential";
        var scope = new ProjectScope(Guid.NewGuid(), Guid.NewGuid());
        var run = Guid.NewGuid();
        var reference = JsonPayload.Reference(Guid.NewGuid(), json);
        using var artifact = new ArtifactCrypto("test-artifact", new Dictionary<string, byte[]>
        {
            ["test-artifact"] = RandomNumberGenerator.GetBytes(32)
        });
        using var vault = new ProviderCredentialVault(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), "test-vault");
        var cipher = artifact.Encrypt(scope, run, reference, "input", json);
        var credential = vault.Encrypt(scope, 7, secret);

        await using (var connection = new NpgsqlConnection(database.Owner))
        {
            await connection.OpenAsync(ct);
            await using var seed = new NpgsqlCommand("""
                INSERT INTO execution.projects(org,project) VALUES (@org,@project);
                INSERT INTO execution.runs(org,project,run_id,deployment_id,manifest_digest,admission_fingerprint,status,budget_limit,start_json)
                VALUES (@org,@project,@run,@run,'fixture','fixture','needs_reconciliation',1,'{}');
                INSERT INTO execution.artifacts(org,project,run_id,artifact_id,digest,size_bytes,kind,cipher,key_id)
                VALUES (@org,@project,@run,@artifact,@digest,@size,'input',@cipher,'test-artifact');
                INSERT INTO execution.provider_credentials(org,project,provider,revision,enabled,key_id,encrypted)
                VALUES (@org,@project,'openai',7,true,'test-vault',@credential);
                """, connection);
            seed.Parameters.AddWithValue("org", scope.OrganizationId);
            seed.Parameters.AddWithValue("project", scope.ProjectId);
            seed.Parameters.AddWithValue("run", run);
            seed.Parameters.AddWithValue("artifact", reference.ArtifactId);
            seed.Parameters.AddWithValue("digest", reference.Sha256);
            seed.Parameters.AddWithValue("size", (int)reference.SizeBytes);
            seed.Parameters.AddWithValue("cipher", cipher);
            seed.Parameters.AddWithValue("credential", credential);
            await seed.ExecuteNonQueryAsync(ct);
        }

        await adopt();
        var stored = Assert.IsType<byte[]>(await database.ExecuteAsync("SELECT cipher FROM execution.artifacts", ct));
        var storedCredential = Assert.IsType<byte[]>(
            await database.ExecuteAsync("SELECT encrypted FROM execution.provider_credentials", ct));
        Assert.Equal(cipher, stored);
        Assert.Equal(credential, storedCredential);
        Assert.Equal(json, artifact.Decrypt(scope, run, reference, "input", artifact.ActiveKeyId, stored));
        Assert.Equal(secret, vault.Decrypt(scope, 7, vault.KeyId, storedCredential));
        var wrongScope = scope with
        {
            ProjectId = Guid.NewGuid()
        };
        Assert.Null(artifact.Decrypt(wrongScope, run, reference, "input", artifact.ActiveKeyId, stored));
        Assert.Null(vault.Decrypt(wrongScope, 7, vault.KeyId, storedCredential));
        using var wrongArtifactKey = new ArtifactCrypto(artifact.ActiveKeyId,
            new Dictionary<string, byte[]> { [artifact.ActiveKeyId] = RandomNumberGenerator.GetBytes(32) });
        using var wrongCredentialKey = new ProviderCredentialVault(
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), vault.KeyId);
        Assert.Null(wrongArtifactKey.Decrypt(scope, run, reference, "input", artifact.ActiveKeyId, stored));
        Assert.Null(wrongCredentialKey.Decrypt(scope, 7, vault.KeyId, storedCredential));
    }

    [PostgresFact]
    public async Task MonthlyTriggerReservesOnceAndSettlesTheOriginalUtcMonth()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = deadline.Token;
        await using var database = await TestDatabase.CreateAsync(ct);
        var migrated = await MigrationProcess.RunAsync(database.Owner, ct, "migrate", "--database", database.Name);
        Assert.True(migrated.ExitCode == 0, migrated.Error);
        await database.ExecuteAsync("""
            INSERT INTO execution.runs(org,project,run_id,deployment_id,manifest_digest,admission_fingerprint,status,budget_limit,start_json)
            VALUES ('00000000-0000-0000-0000-000000000001','00000000-0000-0000-0000-000000000002',
                '00000000-0000-0000-0000-000000000003','00000000-0000-0000-0000-000000000003','fixture','fixture','running',1,'{}');
            INSERT INTO execution.budget_accounts(org,kind,account,limit_usd) VALUES
                ('00000000-0000-0000-0000-000000000001','org','00000000-0000-0000-0000-000000000001',1),
                ('00000000-0000-0000-0000-000000000001','project','00000000-0000-0000-0000-000000000002',1);
            INSERT INTO execution.monthly_budgets(org,kind,account,month,limit_usd)
            SELECT org,kind,account,'2025-02-01',CASE kind WHEN 'org' THEN 0.010 ELSE 0.006 END
            FROM execution.budget_accounts;
            INSERT INTO execution.model_calls(org,project,run_id,call_id,invocation_id,fingerprint,fence,price_version,quote_json,
                                             state,accounting,reserved_usd,created_at,dispatch_attempt)
            SELECT r.org,r.project,r.run_id,call,call,'fixture',call,'60000000-0000-4000-8000-000000000001','{}',
                   'Dispatching','reserved',0.004,'2025-02-28 23:59:59+00',1
            FROM execution.runs r CROSS JOIN (VALUES
                ('00000000-0000-0000-0000-000000000004'::uuid), ('00000000-0000-0000-0000-000000000005'::uuid)) AS ids(call);
            """, ct);
        var scope = new ProjectScope(Guid.Parse("00000000-0000-0000-0000-000000000001"),
            Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var first = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000005");
        await using var runtime = ScopedPostgresConnection.CreateDataSource(database.Runtime);
        await using var connection = await ScopedPostgresConnection.OpenAsync(runtime, scope, ct);
        await using (var zone = new NpgsqlCommand("SET TIME ZONE 'Pacific/Auckland'", connection))
            await zone.ExecuteNonQueryAsync(ct);

        Assert.Equal(1, await AppendAsync(connection, first, "reserve", .004m, 0, ct));
        Assert.Equal(0, await AppendAsync(connection, first, "reserve", .004m, 0, ct));
        var cap = await Assert.ThrowsAsync<PostgresException>(() => AppendAsync(connection, second, "reserve", .004m, 0, ct));
        Assert.Equal("W1901", cap.SqlState);
        Assert.Equal(1L, await database.ExecuteAsync("SELECT count(*) FROM execution.usage_ledger", ct));
        Assert.Equal(2L, await database.ExecuteAsync("""
            SELECT count(*) FROM execution.monthly_budgets
            WHERE month='2025-02-01' AND reserved_usd=0.004 AND spent_usd=0
            """, ct));

        Assert.Equal(1, await AppendAsync(connection, first, "settle", -.004m, .002m, ct));
        Assert.Equal(0, await AppendAsync(connection, first, "settle", -.004m, .002m, ct));
        Assert.Equal(2L, await database.ExecuteAsync("SELECT count(*) FROM execution.usage_ledger", ct));
        Assert.Equal(2L, await database.ExecuteAsync("SELECT count(*) FROM execution.monthly_budgets", ct));
        Assert.Equal(2L, await database.ExecuteAsync("""
            SELECT count(*) FROM execution.monthly_budgets
            WHERE month='2025-02-01' AND reserved_usd=0 AND spent_usd=0.002
            """, ct));
    }

    private static async Task<int> AppendAsync(NpgsqlConnection connection, Guid call, string kind,
        decimal reserved, decimal spent, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO execution.usage_ledger(org,project,run_id,call_id,event_type,reserved_delta,spent_delta,price_version,created_at)
            SELECT org,project,run_id,call_id,@kind,@reserved,@spent,price_version,'2025-03-01 00:00:01+00'
            FROM execution.model_calls WHERE call_id=@call
            ON CONFLICT DO NOTHING
            """, connection);
        command.Parameters.AddWithValue("call", call);
        command.Parameters.AddWithValue("kind", kind);
        command.Parameters.AddWithValue("reserved", reserved);
        command.Parameters.AddWithValue("spent", spent);
        return await command.ExecuteNonQueryAsync(ct);
    }

    private sealed class TestDatabase(string source, string runtime, string name) : IAsyncDisposable
    {
        internal string Name { get; } = name;
        internal string Owner { get; } = ForDatabase(source, name);
        internal string Runtime { get; } = ForDatabase(runtime, name);

        internal static async Task<TestDatabase> CreateAsync(CancellationToken ct)
        {
            var source = Environment.GetEnvironmentVariable("WION_TEST_ADMIN_CONNECTION")!;
            var runtime = Environment.GetEnvironmentVariable("WION_TEST_CONNECTION")!;
            var database = new TestDatabase(source, runtime, "wion_e2e_migration_" + Guid.NewGuid().ToString("N"));
            await RunSqlAsync(source, $"CREATE DATABASE {database.Name}", ct);
            return database;
        }

        internal Task<object?> ExecuteAsync(string sql, CancellationToken ct) => RunSqlAsync(Owner, sql, ct);

        public async ValueTask DisposeAsync()
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await RunSqlAsync(source, $"DROP DATABASE {Name}", deadline.Token);
        }

        private static string ForDatabase(string connection, string database) =>
            new NpgsqlConnectionStringBuilder(connection) { Database = database, Pooling = false }.ConnectionString;

        private static async Task<object?> RunSqlAsync(string connection, string sql, CancellationToken ct)
        {
            await using var client = new NpgsqlConnection(connection);
            await client.OpenAsync(ct);
            await using var command = new NpgsqlCommand(sql, client);
            return await command.ExecuteScalarAsync(ct);
        }
    }
}
