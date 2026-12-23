using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WionAgent.DurableDispatch.Worker;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "dispatch");
builder.Services.AddHostedService(sp => new DurableDispatchService(
    sp.GetRequiredService<IServiceScopeFactory>(),
    sp.GetRequiredService<ILogger<DurableDispatchService>>(),
    TemporalDispatchComposition.ConnectAsync));
await builder.Build().RunAsync();

internal static class TemporalDispatchComposition
{
    internal static async Task<Func<IWorkflowAdmissionReader, IWorkflowEngine>> ConnectAsync()
    {
        var client = await TemporalHost.ConnectAsync();
        return admission => new TemporalWorkflowEngine(client, admission);
    }
}
