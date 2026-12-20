using Npgsql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Temporalio.Worker;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;
using WionAgent.Workflow.Worker;

var builder = Host.CreateApplicationBuilder();
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "workflow");
using var host = builder.Build();
var dynamicActivities = new DynamicControlActivities(host.Services.GetRequiredService<IServiceScopeFactory>());
var identity = host.Services.GetRequiredService<ExecutionHostIdentity>();
await SharedTemporalWorkers.RunAsync(host, ct => identity.DiscoverAsync(host.Services.GetRequiredService<NpgsqlDataSource>(), ct),
    project => new TemporalWorkerOptions(DefaultExecutionProfile.Queue(project, DefaultExecutionProfile.WorkflowQueue))
    { MaxConcurrentActivities = 8, GracefulShutdownTimeout = TimeSpan.FromSeconds(30) }.AddWorkflow<DynamicWorkflow>()
        .AddActivity(dynamicActivities.LoadPlanAsync)
        .AddActivity(dynamicActivities.SwitchAsync).AddActivity(dynamicActivities.FinishAsync)
        .AddActivity(dynamicActivities.GraphAsync).AddActivity(dynamicActivities.ApprovalAsync).AddActivity(dynamicActivities.ResolveApprovalAsync));
