using Microsoft.EntityFrameworkCore;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.PostgreSql.Transactions;
using Xunit;

namespace WionAgent.Persistence.IntegrationTests;

public sealed class ScopedPersistenceTests
{
    [PostgresFact]
    public async Task OneConnectionPoolAlternatesTenantScopeAndEFReadsUncommittedScopedWrites()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        var first = new ProjectScope(Guid.NewGuid(), Guid.NewGuid());
        var second = new ProjectScope(Guid.NewGuid(), Guid.NewGuid());
        await CreateProjectsAsync(first, second, ct);

        var id = Guid.NewGuid();
        var controlConnection = Environment.GetEnvironmentVariable("WION_TEST_CONTROL_CONNECTION");
        var config = new NpgsqlConnectionStringBuilder(controlConnection)
        {
            MaxPoolSize = 1
        };
        await using var source = ScopedPostgresConnection.CreateDataSource(config.ConnectionString);

        await using (var connection = await ScopedPostgresConnection.OpenAsync(source, first, ct))
        {
            var committed = await PostgresTransactionRunner.RunAsync(
                connection,
                async (transaction, token) =>
                {
                    await WriteAsync(connection, transaction, first, id, "first", token);
                    await using var read = ReadContext(connection, first);
                    await read.Database.UseTransactionAsync(transaction, token);
                    Assert.Equal("first", await ReadDraftNameAsync(read, id, token));
                    return true;
                },
                ct);
            Assert.True(committed);
        }

        await using (var connection = await ScopedPostgresConnection.OpenAsync(source, second, ct))
        {
            await AssertInvisibleAndRollBackAsync(connection, second, id, ct);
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
            Assert.Equal("first", await ReadDraftNameAsync(read, id, ct));
        }

        await using (var connection = await ScopedPostgresConnection.OpenAsync(source, second, ct))
        {
            await using var read = ReadContext(connection, second);
            Assert.False(await read.Scoped<DraftRow>().AnyAsync(row => row.Id == id, ct));
        }
    }

    private static async Task AssertInvisibleAndRollBackAsync(
        NpgsqlConnection connection,
        ProjectScope scope,
        Guid id,
        CancellationToken ct)
    {
        await using var read = ReadContext(connection, scope);
        Assert.False(await read.Scoped<DraftRow>().AnyAsync(row => row.Id == id, ct));
        await using var unscoped = new NpgsqlCommand("SELECT count(*) FROM control.drafts WHERE id=@id", connection);
        unscoped.Parameters.AddWithValue("id", id);
        Assert.Equal(0L, await unscoped.ExecuteScalarAsync(ct));

        var committed = await PostgresTransactionRunner.RunAsync(
            connection,
            async (transaction, token) =>
            {
                await WriteAsync(connection, transaction, scope, id, "rolled_back", token);
                return false;
            },
            ct);
        Assert.False(committed);
        Assert.False(await read.Scoped<DraftRow>().AnyAsync(row => row.Id == id, ct));

        using var canceled = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PostgresTransactionRunner.RunAsync(
                connection,
                async (transaction, token) =>
                {
                    await WriteAsync(connection, transaction, scope, id, "canceled", token);
                    canceled.Cancel();
                    canceled.Token.ThrowIfCancellationRequested();
                    return true;
                },
                ct));
    }

    private static Task<string> ReadDraftNameAsync(ControlReadDbContext read, Guid id, CancellationToken ct) =>
        read.Scoped<DraftRow>()
            .Where(row => row.Id == id)
            .Select(row => row.Name)
            .SingleAsync(ct);

    private static async Task CreateProjectsAsync(ProjectScope first, ProjectScope second, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("WION_TEST_ADMIN_CONNECTION"));
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "INSERT INTO execution.projects(org,project) VALUES (@firstOrg,@firstProject), (@secondOrg,@secondProject)",
            connection);
        command.Parameters.AddWithValue("firstOrg", first.OrganizationId);
        command.Parameters.AddWithValue("firstProject", first.ProjectId);
        command.Parameters.AddWithValue("secondOrg", second.OrganizationId);
        command.Parameters.AddWithValue("secondProject", second.ProjectId);
        Assert.Equal(2, await command.ExecuteNonQueryAsync(ct));
    }

    private static ControlReadDbContext ReadContext(NpgsqlConnection connection, ProjectScope scope)
    {
        var options = new DbContextOptionsBuilder<ControlReadDbContext>()
            .UseNpgsql(connection)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .Options;
        return new ControlReadDbContext(options, scope);
    }

    private static async Task WriteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope scope,
        Guid id,
        string name,
        CancellationToken ct)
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
