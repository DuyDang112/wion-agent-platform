using Npgsql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Temporalio.Worker;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;
using WionAgent.Tool.Worker;
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "tool");
builder.Services.AddKeyedScoped<IToolInvoker, ReadOnlyOrderTool>("orders.lookup-tool.v1");
builder.Services.AddRegisteredConnectors(includeMutation: true);
using var host = builder.Build();
var dynamicActivities = new DynamicToolActivities(host.Services.GetRequiredService<IServiceScopeFactory>());
var identity = host.Services.GetRequiredService<ExecutionHostIdentity>();
await SharedTemporalWorkers.RunAsync(host, ct => identity.DiscoverAsync(host.Services.GetRequiredService<NpgsqlDataSource>(), ct),
    project => new TemporalWorkerOptions(DefaultExecutionProfile.Queue(project, DefaultExecutionProfile.ToolQueue)) { MaxConcurrentActivities = 8, GracefulShutdownTimeout = TimeSpan.FromSeconds(30) }
    .AddActivity(dynamicActivities.ExecuteAsync));
