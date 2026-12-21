using Npgsql;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.ControlPlane.Api;

/// <summary>One non-owner Control Plane data source per process.</summary>
internal sealed class ControlConnectionPool(string connectionString) : IAsyncDisposable
{
    internal NpgsqlDataSource Source { get; } = ScopedPostgresConnection.CreateDataSource(connectionString);

    internal Task<NpgsqlConnection> OpenAsync(Guid org, Guid project, CancellationToken ct) =>
        ScopedPostgresConnection.OpenAsync(Source, org, project, ct);

    public ValueTask DisposeAsync() => Source.DisposeAsync();
}
