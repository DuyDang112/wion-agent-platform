using Microsoft.Extensions.DependencyInjection;
using WionAgent.Business.OrderManagement;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Tasks;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Execution.TaskWorker;

internal static class TaskWorkerComposition
{
    public static void AddTaskAdapters(this IServiceCollection services)
    {
        var legacy = Environment.GetEnvironmentVariable("WION_ENABLE_LEGACY_ORDER_MODULE");
        if (legacy == "true" || legacy is null && !ProductionConfiguration.Enabled)
        {
            new OrderManagementModule().ConfigureServices(services);
        }

        services.AddRegisteredConnectors(includeMutation: true);
        (TaskKind Kind, Type Executor)[] registrations =
        [
            (TaskKind.Custom, typeof(BusinessActivityExecutor)),
            (TaskKind.Rule, typeof(DeterministicTaskExecutor)),
            (TaskKind.Decision, typeof(DeterministicTaskExecutor)),
            (TaskKind.Transform, typeof(DeterministicTaskExecutor)),
            (TaskKind.Validation, typeof(DeterministicTaskExecutor)),
            (TaskKind.RegisteredTool, typeof(GovernedToolTaskExecutor)),
            (TaskKind.Http, typeof(GovernedToolTaskExecutor)),
            (TaskKind.Mcp, typeof(GovernedToolTaskExecutor))
        ];
        services.AddSingleton(new TaskExecutorRegistry(registrations, Enum.GetValues<TaskKind>()));

        var executorTypes = registrations
            .Select(registration => registration.Executor)
            .Distinct();
        foreach (var executorType in executorTypes)
        {
            services.AddScoped(executorType);
        }

        services.AddScoped(sp => new TaskRuntime(
            sp.GetRequiredService<TaskExecutorRegistry>(),
            type => (ITaskExecutor)sp.GetRequiredService(type)));
    }
}
