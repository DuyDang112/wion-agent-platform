using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Temporalio.Worker;
using WionAgent.Business.OrderManagement;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Tasks;
using WionAgent.Runtime.Temporal;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Execution.TaskWorker;

internal static class TaskWorkerComposition
{
    public static void AddTaskAdapters(this IServiceCollection services, IReadOnlyList<string> pools)
    {
        var executors = new List<(TaskKind, Type)>();
        var required = new List<TaskKind>();
        if (pools.Contains("activity"))
        {
            required.AddRange([TaskKind.Custom, TaskKind.Rule, TaskKind.Decision, TaskKind.Transform, TaskKind.Validation]);
            var legacy = Environment.GetEnvironmentVariable("WION_ENABLE_LEGACY_ORDER_MODULE");
            if (legacy == "true" || legacy is null && !ProductionConfiguration.Enabled)
                new OrderManagementModule().ConfigureServices(services);
            services.AddScoped<BusinessActivityExecutor>();
            executors.Add((TaskKind.Custom, typeof(BusinessActivityExecutor)));
            services.AddScoped<DeterministicTaskExecutor>();
            executors.Add((TaskKind.Rule, typeof(DeterministicTaskExecutor)));
            executors.Add((TaskKind.Decision, typeof(DeterministicTaskExecutor)));
            executors.Add((TaskKind.Transform, typeof(DeterministicTaskExecutor)));
            executors.Add((TaskKind.Validation, typeof(DeterministicTaskExecutor)));
        }
        if (pools.Contains("tool"))
        {
            required.AddRange([TaskKind.LegacyTool, TaskKind.Http, TaskKind.Mcp]);
            services.AddKeyedScoped<IToolInvoker, ReadOnlyOrderTool>("orders.lookup-tool.v1");
            services.AddRegisteredConnectors(includeMutation: true);
            services.AddScoped<GovernedToolTaskExecutor>();
            executors.Add((TaskKind.LegacyTool, typeof(GovernedToolTaskExecutor)));
            executors.Add((TaskKind.Http, typeof(GovernedToolTaskExecutor)));
            executors.Add((TaskKind.Mcp, typeof(GovernedToolTaskExecutor)));
        }
        services.AddSingleton(new TaskExecutorRegistry(executors, required));
        services.AddScoped<ITaskRuntime>(sp => new TaskRuntime(sp.GetRequiredService<IPinnedTaskReader>(),
            sp.GetRequiredService<IRunJsonArtifacts>(), sp.GetRequiredService<TaskExecutorRegistry>(),
            type => (ITaskExecutor)sp.GetRequiredService(type)));
    }

    public static TemporalWorkerGroup[] WorkerGroups(IServiceProvider services, TaskWorkerOptions options)
    {
        var db = services.GetRequiredService<NpgsqlDataSource>();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var control = new DynamicControlActivities(scopes);
        var task = new TaskActivities(scopes);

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
                    "activity" => worker.AddActivity(task.ExecuteBusinessAsync),
                    "tool" => worker.AddActivity(task.ExecuteToolAsync),
                    _ => throw new InvalidOperationException("Unregistered Task Worker pool.")
                };
            }
        }).ToArray();
    }
}
