using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Tasks;

public sealed class TaskExecutorRegistry
{
    private readonly IReadOnlyDictionary<TaskKind, Type> executors;

    public TaskExecutorRegistry(IEnumerable<(TaskKind Kind, Type Executor)> registrations, IEnumerable<TaskKind> required)
    {
        var entries = new Dictionary<TaskKind, Type>();
        foreach (var (kind, type) in registrations)
        {
            if (!Enum.IsDefined(kind) || type.IsAbstract || !typeof(ITaskExecutor).IsAssignableFrom(type) ||
                !entries.TryAdd(kind, type))
                throw new InvalidOperationException($"Invalid or duplicate executor registration for {kind}.");
        }
        foreach (var kind in required)
            if (!entries.ContainsKey(kind))
                throw new InvalidOperationException($"Missing executor registration for {kind}.");
        executors = entries;
    }

    internal Type? Find(TaskKind kind) => executors.GetValueOrDefault(kind);
}
