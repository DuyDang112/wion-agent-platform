using Npgsql;
using WionAgent.Persistence.PostgreSql;

namespace WionAgent.ControlPlane.Api;

internal sealed class ControlSchemaStartup(NpgsqlDataSource runtime, ControlConnectionPool control) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.WhenAll(
        PlatformSchema.RequireAsync(runtime, cancellationToken),
        PlatformSchema.RequireAsync(control.Source, cancellationToken));

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
