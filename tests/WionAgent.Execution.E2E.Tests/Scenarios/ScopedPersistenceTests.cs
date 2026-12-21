using Microsoft.EntityFrameworkCore;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.PostgreSql.Transactions;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ScopedPersistenceTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task OneConnectionPoolAlternatesTenantScopeAndEFReadsUncommittedScopedWrites()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        using var other = await fixture.NewTenantAsync(ct);
        var first = fixture.Tenant.Scope;
        var second = other.Scope;
        var id = Guid.NewGuid();
        var config = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("WION_TEST_CONNECTION"))
        {
            Username = "wion_control",
            Password = "wion-control-local",
            MaxPoolSize = 1
        };
        await using var source = ScopedPostgresConnection.CreateDataSource(config.ConnectionString);
        await using (var connection = await ScopedPostgresConnection.OpenAsync(source, first, ct))
        {
            Assert.True(await PostgresTransactionRunner.RunAsync(connection, async (tx, token) =>
            {
                await WriteAsync(connection, tx, first, id, "first", token);
                await using var read = ReadContext(connection, first);
                await read.Database.UseTransactionAsync(tx, token);
                Assert.Equal("first", await read.Scoped<DraftRow>().Where(row => row.Id == id)
                    .Select(row => row.Name).SingleAsync(token));
                return true;
            }, ct));
        }

        await using (var connection = await ScopedPostgresConnection.OpenAsync(source, second, ct))
        {
            await using var read = ReadContext(connection, second);
            Assert.False(await read.Scoped<DraftRow>().AnyAsync(row => row.Id == id, ct));
            await using var unscoped = new NpgsqlCommand("SELECT count(*) FROM control.drafts WHERE id=@id", connection);
            unscoped.Parameters.AddWithValue("id", id);
            Assert.Equal(0L, await unscoped.ExecuteScalarAsync(ct));
            Assert.False(await PostgresTransactionRunner.RunAsync(connection, async (tx, token) =>
            {
                await WriteAsync(connection, tx, second, id, "rolled_back", token);
                return false;
            }, ct));
            Assert.False(await read.Scoped<DraftRow>().AnyAsync(row => row.Id == id, ct));

            using var canceled = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                PostgresTransactionRunner.RunAsync(connection, async (tx, token) =>
                {
                    await WriteAsync(connection, tx, second, id, "canceled", token);
                    canceled.Cancel();
                    canceled.Token.ThrowIfCancellationRequested();
                    return true;
                }, ct));
        }

        await using (var connection = await source.OpenConnectionAsync(ct))
        {
            await using var unbound = new NpgsqlCommand("SELECT count(*) FROM control.drafts WHERE id=@id", connection);
            unbound.Parameters.AddWithValue("id", id);
            Assert.Equal(0L, await unbound.ExecuteScalarAsync(ct));
        }

        await using (var connection = await ScopedPostgresConnection.OpenAsync(source, first, ct))
        {
            await using var read = ReadContext(connection, first);
            Assert.Equal("first", await read.Scoped<DraftRow>().Where(row => row.Id == id)
                .Select(row => row.Name).SingleAsync(ct));
        }
        await using (var connection = await ScopedPostgresConnection.OpenAsync(source, second, ct))
        {
            await using var read = ReadContext(connection, second);
            Assert.False(await read.Scoped<DraftRow>().AnyAsync(row => row.Id == id, ct));
        }
    }

    private static ControlReadDbContext ReadContext(NpgsqlConnection connection, ProjectScope scope) =>
        new(new DbContextOptionsBuilder<ControlReadDbContext>().UseNpgsql(connection)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, scope);

    private static async Task WriteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectScope scope, Guid id, string name, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO control.drafts(org,project,id,kind,name,body)
            VALUES (@org,@project,@id,'workflow',@name,'{}')
            """, connection, transaction);
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("project", scope.ProjectId);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("name", name);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(ct));
    }
}
