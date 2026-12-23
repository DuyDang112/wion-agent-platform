using Npgsql;

namespace WionAgent.Persistence.PostgreSql.Tenancy;

/// <summary>
/// Holds the Control database pool separately from the runtime-role pool.
/// </summary>
public sealed class ControlDataSource(string connectionString) : IAsyncDisposable
{
    public NpgsqlDataSource Source { get; } = ScopedPostgresConnection.CreateDataSource(connectionString);

    public ValueTask DisposeAsync() => Source.DisposeAsync();
}
