using Npgsql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Temporalio.Worker;
using WionAgent.Activity.Worker;
using WionAgent.Business.OrderManagement;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "activity");
new OrderManagementModule().ConfigureServices(builder.Services);
builder.Services.AddScoped<BusinessActivityExecutor>();
using var host = builder.Build();
var activities = new BusinessActivities(host.Services.GetRequiredService<IServiceScopeFactory>());
var identity = host.Services.GetRequiredService<ExecutionHostIdentity>();
await SharedTemporalWorkers.RunAsync(host, ct => identity.DiscoverAsync(host.Services.GetRequiredService<NpgsqlDataSource>(), ct),
    project => new TemporalWorkerOptions(DefaultExecutionProfile.Queue(project, DynamicExecution.ActivityQueue))
    {
        MaxConcurrentActivities = 8,
        GracefulShutdownTimeout = TimeSpan.FromSeconds(30)
    }.AddActivity(activities.ExecuteAsync));
