using Microsoft.Extensions.Hosting;
using Npgsql;
using WionAgent.Persistence.PostgreSql;

namespace WionAgent.Runtime.Infrastructure;

internal sealed class WorkerSchemaStartup(NpgsqlDataSource source) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => PlatformSchema.RequireAsync(source, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
