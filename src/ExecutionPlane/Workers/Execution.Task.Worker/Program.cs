using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using WionAgent.Execution.TaskWorker;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

var workflowSlots = Environment.GetEnvironmentVariable("WION_TASK_QUEUES") switch
{
    null or "all" => TaskPoolWorkerSlots.LoadWorkflow(),
    "execution" => null,
    _ => throw new InvalidOperationException("WION_TASK_QUEUES must be 'all' or 'execution'.")
};

var builder = Host.CreateApplicationBuilder(args);
var taskSlots = TaskPoolWorkerSlots.LoadTask();
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "task");
builder.Services.AddTaskAdapters();

using var host = builder.Build();
var db = host.Services.GetRequiredService<NpgsqlDataSource>();
var identity = host.Services.GetRequiredService<ExecutionHostIdentity>();
var scopes = host.Services.GetRequiredService<IServiceScopeFactory>();
var task = new TaskActivities(scopes);
var control = new DynamicControlActivities(scopes);
var maxProjects = Math.Min(taskSlots.MaxProjects, workflowSlots?.MaxProjects ?? taskSlots.MaxProjects);

var group = new TemporalWorkerGroup(
    "task",
    ct => identity.DiscoverAsync(db, ct),
    project =>
    {
        var execution = taskSlots.ForProject(project, ExecutionTopology.TaskQueue)
            .AddActivity(task.ExecuteAsync);
        if (workflowSlots is null)
        {
            return [execution];
        }

        var workflow = workflowSlots.ForProject(project, ExecutionTopology.WorkflowQueue)
            .AddWorkflow<DynamicWorkflow>()
            .AddActivity(control.LoadPlanAsync)
            .AddActivity(control.SwitchAsync)
            .AddActivity(control.FinishAsync)
            .AddActivity(control.GraphAsync)
            .AddActivity(control.ApprovalAsync)
            .AddActivity(control.ResolveApprovalAsync);

        return [workflow, execution];
    },
    maxProjects);

await SharedTemporalWorkers.RunAsync(host, group);
