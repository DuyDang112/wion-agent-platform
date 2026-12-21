using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Temporalio.Worker;
using WionAgent.Business.OrderManagement;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

namespace WionAgent.Execution.TaskWorker;

internal static class TaskWorkerComposition
{
    public static void AddTaskAdapters(this IServiceCollection services, IReadOnlyList<string> pools)
    {
        if (pools.Contains("activity"))
        {
            new OrderManagementModule().ConfigureServices(services);
            services.AddScoped<BusinessActivityExecutor>();
        }
        if (pools.Contains("tool"))
        {
            services.AddKeyedScoped<IToolInvoker, ReadOnlyOrderTool>("orders.lookup-tool.v1");
            services.AddRegisteredConnectors(includeMutation: true);
        }
    }

    public static TemporalWorkerGroup[] WorkerGroups(IServiceProvider services, TaskWorkerOptions options)
    {
        var db = services.GetRequiredService<NpgsqlDataSource>();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var control = new DynamicControlActivities(scopes);
        var activity = new BusinessActivities(scopes);
        var tool = new DynamicToolActivities(scopes);

        return options.Pools.Select(pool =>
        {
            var identity = services.GetRequiredKeyedService<ExecutionHostIdentity>(pool);
            var (queue, budget) = pool switch
            {
                "workflow" => (DefaultExecutionProfile.WorkflowQueue, Math.Min(options.WorkflowSlots, options.ControlSlots)),
                "activity" => (DynamicExecution.ActivityQueue, options.ActivitySlots),
                "tool" => (DefaultExecutionProfile.ToolQueue, options.ToolSlots),
                _ => throw new InvalidOperationException("Unregistered Task Worker pool.")
            };

            return new TemporalWorkerGroup(pool, ct => identity.DiscoverAsync(db, ct), Configure,
                budget / options.ProjectSlots);

            TemporalWorkerOptions Configure(ProjectScope project)
            {
                var worker = new TemporalWorkerOptions(DefaultExecutionProfile.Queue(project, queue))
                {
                    MaxConcurrentActivities = options.ProjectSlots,
                    MaxConcurrentWorkflowTasks = options.ProjectSlots,
                    MaxConcurrentActivityTaskPolls = 2,
                    MaxConcurrentWorkflowTaskPolls = 2,
                    MaxCachedWorkflows = 16,
                    GracefulShutdownTimeout = TimeSpan.FromSeconds(30)
                };

                return pool switch
                {
                    "workflow" => worker.AddWorkflow<DynamicWorkflow>().AddActivity(control.LoadPlanAsync)
                        .AddActivity(control.SwitchAsync).AddActivity(control.FinishAsync).AddActivity(control.GraphAsync)
                        .AddActivity(control.ApprovalAsync).AddActivity(control.ResolveApprovalAsync),
                    "activity" => worker.AddActivity(activity.ExecuteAsync),
                    "tool" => worker.AddActivity(tool.ExecuteAsync),
                    _ => throw new InvalidOperationException("Unregistered Task Worker pool.")
                };
            }
        }).ToArray();
    }
}
