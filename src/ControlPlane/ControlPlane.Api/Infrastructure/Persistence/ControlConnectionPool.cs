using Npgsql;

namespace WionAgent.ControlPlane.Api;

/// <summary>One control-plane pool per process; every checkout establishes explicit scope.</summary>
internal sealed class ControlConnectionPool : IAsyncDisposable
{
    internal NpgsqlDataSource Source { get; }

    internal ControlConnectionPool(string connectionString)
    {
        var config = new NpgsqlConnectionStringBuilder(connectionString);
        if (config.NoResetOnClose || config.Multiplexing) throw new InvalidOperationException("Unsafe connection pooling.");
        Source = NpgsqlDataSource.Create(config.ConnectionString);
    }

    internal async Task<NpgsqlConnection> OpenAsync(Guid org, Guid project, CancellationToken ct)
    {
        var c = await Source.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = new NpgsqlCommand("SELECT set_config('wion.org',@org,false),set_config('wion.project',@project,false)", c);
            cmd.Parameters.AddWithValue("org", org.ToString());
            cmd.Parameters.AddWithValue("project", project.ToString());
            await cmd.ExecuteNonQueryAsync(ct);
            return c;
        }
        catch { await c.DisposeAsync(); throw; }
    }

    public ValueTask DisposeAsync() => Source.DisposeAsync();
}
