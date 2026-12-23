using Temporalio.Worker;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Temporal;

public sealed class TaskPoolWorkerSlots
{
    private const string ProjectSlotsSetting = "WION_TASK_PROJECT_SLOTS";
    private const string WorkflowProjectSlotsSetting = "WION_WORKFLOW_PROJECT_SLOTS";
    private readonly int _projectSlots;

    private TaskPoolWorkerSlots(
        int projectSlots,
        int hostSlots)
    {
        _projectSlots = projectSlots;
        MaxProjects = hostSlots / projectSlots;
    }

    public int MaxProjects
    {
        get;
    }

    public static TaskPoolWorkerSlots LoadWorkflow()
    {
        var setting = Environment.GetEnvironmentVariable(WorkflowProjectSlotsSetting) is null
            ? ProjectSlotsSetting
            : WorkflowProjectSlotsSetting;
        var projectSlots = Read(setting, 8, 2, 16);
        var workflowSlots = Read("WION_TASK_WORKFLOW_SLOTS", 512, projectSlots, 1024);
        var controlSlots = Read("WION_TASK_CONTROL_SLOTS", 512, projectSlots, 1024);
        return new(projectSlots, Math.Min(workflowSlots, controlSlots));
    }

    public static TaskPoolWorkerSlots LoadTask()
    {
        var projectSlots = Read(ProjectSlotsSetting, 8, 2, 16);
        var taskSlots = Read("WION_TASK_EXECUTION_SLOTS", 512, projectSlots, 1024);
        return new(projectSlots, taskSlots);
    }

    public TemporalWorkerOptions ForProject(
        ProjectScope project,
        string queue) =>
        new(ExecutionTopology.Queue(project, queue))
        {
            MaxConcurrentActivities = _projectSlots,
            MaxConcurrentWorkflowTasks = _projectSlots,
            MaxConcurrentActivityTaskPolls = 2,
            MaxConcurrentWorkflowTaskPolls = 2,
            MaxCachedWorkflows = 16,
            GracefulShutdownTimeout = TimeSpan.FromSeconds(30)
        };

    private static int Read(
        string name,
        int fallback,
        int min,
        int max)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is null)
        {
            return fallback;
        }

        if (!int.TryParse(value, out var count) || count < min || count > max)
        {
            throw new InvalidOperationException($"Invalid {name}.");
        }

        return count;
    }
}
