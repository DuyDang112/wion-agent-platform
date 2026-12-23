using Npgsql;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Persistence.PostgreSql.Tenancy;

public static class ScopedPostgresConnection
{
    public static NpgsqlDataSource CreateDataSource(string connectionString)
    {
        var config = new NpgsqlConnectionStringBuilder(connectionString);
        if (config.NoResetOnClose || config.Multiplexing)
            throw new InvalidOperationException("Scoped connections require reset and no multiplexing.");
        return NpgsqlDataSource.Create(config.ConnectionString);
    }

    public static Task<NpgsqlConnection> OpenAsync(
        NpgsqlDataSource source,
        ProjectScope scope,
        CancellationToken ct) =>
        OpenAsync(source, scope.OrganizationId, scope.ProjectId, ct);

    public static async Task<NpgsqlConnection> OpenAsync(
        NpgsqlDataSource source,
        Guid organization,
        Guid project,
        CancellationToken ct)
    {
        var connection = await source.OpenConnectionAsync(ct);
        try
        {
            await BindAsync(connection, organization, project, ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static async Task BindAsync(
        NpgsqlConnection connection,
        Guid organization,
        Guid project,
        CancellationToken cancellationToken)
    {
        await using var bind = new NpgsqlCommand(
            "SELECT set_config('wion.org',@org,false), set_config('wion.project',@project,false)", connection);
        bind.Parameters.AddWithValue("org", organization.ToString());
        bind.Parameters.AddWithValue("project", project.ToString());
        await bind.ExecuteNonQueryAsync(cancellationToken);
    }
}
