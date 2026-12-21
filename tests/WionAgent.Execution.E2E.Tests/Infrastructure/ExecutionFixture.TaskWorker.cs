using System.Net;
using System.Net.Sockets;
using Npgsql;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    internal async Task GrantFixtureOrganizationAdminAsync(TestTenant? tenant = null)
    {
        await using var connection = await _admin.OpenConnectionAsync();
        await using var grant = new NpgsqlCommand("""
            INSERT INTO control.org_members(org,subject,role) VALUES(@org,'local:platform-admin','admin')
            ON CONFLICT DO NOTHING
            """, connection);
        grant.Parameters.AddWithValue("org", (tenant ?? Tenant).Scope.OrganizationId);
        await grant.ExecuteNonQueryAsync();
    }

    internal async Task<Uri> StartConsolidatedWorkerAsync(int? projectSlots = null, bool enableTasks = false, bool legacyOrderModule = true)
    {
        foreach (var pool in new[] { "Workflow", "Activity", "Tool" })
            await StopAsync(pool);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        Start("Task", probePort: port, taskProjectSlots: projectSlots, enableTasks: enableTasks, legacyOrderModule: legacyOrderModule);
        return new($"http://127.0.0.1:{port}");
    }

    internal async Task RestoreDedicatedWorkersAsync()
    {
        await StopAsync("Task");
        foreach (var pool in new[] { "Workflow", "Activity", "Tool" })
            Start(pool);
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
