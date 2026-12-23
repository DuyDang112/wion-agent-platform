using Npgsql;
using WionAgent.Persistence.PostgreSql;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.ControlPlane.Host.Hosting;

internal sealed class ControlSchemaStartup(
    NpgsqlDataSource runtime,
    ControlDataSource control) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.WhenAll(
        PlatformSchema.RequireAsync(runtime, cancellationToken),
        PlatformSchema.RequireAsync(control.Source, cancellationToken));

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
