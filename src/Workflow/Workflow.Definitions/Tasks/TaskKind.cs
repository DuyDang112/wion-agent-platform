namespace WionAgent.Workflow.Definitions;

public enum TaskKind
{
    Http = 1,
    Mcp = 2,
    Rule = 3,
    Decision = 4,
    Transform = 5,
    Validation = 6,
    Custom = 7,
    RegisteredTool = 8
}

public static class TaskKindExtensions
{
    public static bool IsPure(this TaskKind kind) =>
        kind is TaskKind.Rule or TaskKind.Decision or TaskKind.Transform or TaskKind.Validation;
}
