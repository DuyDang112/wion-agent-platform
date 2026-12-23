using System.Net;
using System.Net.Sockets;
using Npgsql;
using Xunit;

namespace WionAgent.Execution.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    internal async Task<Uri> RestartWithProbeAsync(
        string worker,
        int? projectSlots = null,
        bool enableTasks = false,
        bool legacyOrderModule = true,
        bool shared = false)
    {
        await StopAsync(worker);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Start(
            worker,
            probePort: port,
            taskProjectSlots: projectSlots,
            enableTasks: enableTasks,
            legacyOrderModule: legacyOrderModule,
            shared: shared);
        return new($"http://127.0.0.1:{port}");
    }

    internal async Task RestoreTaskWorkerAsync()
    {
        await StopAsync("Task");
        Start("Task");
    }

    internal async Task SetWorkerGrantAsync(string pool, bool enabled)
    {
        await using var conn = await _admin.OpenConnectionAsync();
        await using var update = new NpgsqlCommand("""
            UPDATE execution.worker_credentials SET enabled=@enabled
            WHERE org=@org AND project=@project AND pool=@pool
            """, conn);
        update.Parameters.AddWithValue("enabled", enabled);
        update.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        update.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        update.Parameters.AddWithValue("pool", pool);
        Assert.Equal(1, await update.ExecuteNonQueryAsync());
    }
}
