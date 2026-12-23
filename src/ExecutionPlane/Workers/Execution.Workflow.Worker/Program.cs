using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using WionAgent.Execution.TaskWorker;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

var builder = Host.CreateApplicationBuilder(args);
var slots = TaskPoolWorkerSlots.LoadWorkflow();
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "task");

using var host = builder.Build();
var db = host.Services.GetRequiredService<NpgsqlDataSource>();
var identity = host.Services.GetRequiredService<ExecutionHostIdentity>();
var activities = new DynamicControlActivities(host.Services.GetRequiredService<IServiceScopeFactory>());
var group = new TemporalWorkerGroup(
    "task",
    ct => identity.DiscoverAsync(db, ct),
    project =>
    [
        slots.ForProject(project, ExecutionTopology.WorkflowQueue)
            .AddWorkflow<DynamicWorkflow>()
            .AddActivity(activities.LoadPlanAsync)
            .AddActivity(activities.SwitchAsync)
            .AddActivity(activities.FinishAsync)
            .AddActivity(activities.GraphAsync)
            .AddActivity(activities.ApprovalAsync)
            .AddActivity(activities.ResolveApprovalAsync)
    ],
    slots.MaxProjects);

await SharedTemporalWorkers.RunAsync(host, group);
