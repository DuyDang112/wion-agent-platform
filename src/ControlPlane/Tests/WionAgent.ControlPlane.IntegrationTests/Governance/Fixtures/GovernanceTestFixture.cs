using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net.Http.Headers;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Tests.Governance.Fixtures;

internal sealed class GovernanceTestFixture(
    PlatformTestDatabase database,
    ControlTestDatabase seed,
    ControlHostFactory host,
    IReadOnlyDictionary<string, string> tokens) : IAsyncDisposable
{
    internal static ProjectScope Scope => ControlTestDatabase.A1;

    internal static string OrganizationRoute => $"/v1/organizations/{Scope.OrganizationId}";

    internal static string Project => $"{OrganizationRoute}/projects/{Scope.ProjectId}";

    internal NpgsqlDataSource Runtime => host.Services.GetRequiredService<NpgsqlDataSource>();

    internal ArtifactCrypto Crypto => host.Services.GetRequiredService<ArtifactCrypto>();

    internal ExecutionEnvironment Worker(string pool) => seed.WorkerEnvironment(pool, Scope);

    internal static async Task<GovernanceTestFixture> StartAsync(
        PlatformTestPostgres postgres,
        CancellationToken cancellationToken)
    {
        var database = await postgres.CreateEmptyAsync(cancellationToken);
        var control = new NpgsqlConnectionStringBuilder(database.Control) { MaxPoolSize = 4 };
        database = database with
        {
            Control = control.ConnectionString
        };
        var seed = new ControlTestDatabase(database);
        await seed.PrepareAsync(cancellationToken);
        var tokens = ControlTestDatabase.CreateRoleTokens();
        return new GovernanceTestFixture(database, seed, seed.OpenHost(tokens), tokens);
    }

    internal HttpClient Client(string role = "platform-admin")
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[role]);
        return client;
    }

    internal async Task<NpgsqlConnection> OpenOwnerAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    internal async Task<T> ScalarAsync<T>(
        string sql,
        Guid project,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenOwnerAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("org", Scope.OrganizationId);
        command.Parameters.AddWithValue("project", project);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    internal async Task ExecuteOwnerAsync(
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenOwnerAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal async Task ProvisionWorkerTemplatesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenOwnerAsync(cancellationToken);
        foreach (var pool in new[] { "agent", "task", "operator", "dispatch" })
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO execution.worker_pool_templates(pool,token_hash) VALUES(@pool,@hash)
                """, connection);
            command.Parameters.AddWithValue("pool", pool);
            command.Parameters.AddWithValue("hash", ExecutionEnvironment.HashToken(Worker(pool).Token));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync() => host.DisposeAsync();
}
