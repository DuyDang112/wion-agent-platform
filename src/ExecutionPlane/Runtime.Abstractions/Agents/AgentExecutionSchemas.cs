namespace WionAgent.Runtime.Abstractions;

public sealed record AgentExecutionSchemas(string Input, string Output)
{
    public string? Instruction { get; init; }
}
