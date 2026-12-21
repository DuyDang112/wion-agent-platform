namespace WionAgent.Execution.TaskWorker;

internal sealed record TaskWorkerOptions(string[] Pools, int ProjectSlots, int WorkflowSlots,
    int ControlSlots, int ActivitySlots, int ToolSlots)
{
    public static TaskWorkerOptions Load()
    {
        var pools = (Environment.GetEnvironmentVariable("WION_TASK_POOLS") ?? "workflow,activity,tool")
            .Split(',', StringSplitOptions.TrimEntries);
        if (pools.Any(pool => pool is not ("workflow" or "activity" or "tool")) || pools.Distinct().Count() != pools.Length)
            throw new InvalidOperationException("Invalid WION_TASK_POOLS.");

        int projectSlots = Read("WION_TASK_PROJECT_SLOTS", 8, 2, 16);
        return new(pools, projectSlots,
            Read("WION_TASK_WORKFLOW_SLOTS", 512, projectSlots, 1024),
            Read("WION_TASK_CONTROL_SLOTS", 512, projectSlots, 1024),
            Read("WION_TASK_ACTIVITY_SLOTS", 512, projectSlots, 1024),
            Read("WION_TASK_TOOL_SLOTS", 512, projectSlots, 1024));
    }

    private static int Read(string name, int fallback, int min, int max)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is null) return fallback;
        return int.TryParse(value, out int count) && count >= min && count <= max
            ? count : throw new InvalidOperationException($"Invalid {name}.");
    }
}
