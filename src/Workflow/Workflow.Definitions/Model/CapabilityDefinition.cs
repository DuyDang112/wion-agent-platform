namespace WionAgent.Workflow.Definitions;

/// <summary>Declarative capability descriptor. HandlerKey is a pre-registered implementation, not a CLR type name.</summary>
public sealed record CapabilityDefinition
{
    public string Name { get; init; } = "";
    public int Version { get; init; } = 1;
    public string Kind { get; init; } = "";
    public string InputSchema { get; init; } = "";
    public string OutputSchema { get; init; } = "";
    public string? HandlerKey { get; init; }
    public string? Instruction { get; init; }
    public bool ReadOnly { get; init; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AgentProfile? AgentProfile { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ModelVersionId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public McpToolBinding? Mcp { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TaskSpec? TaskSpec { get; init; }
    public string Reference => $"{Name}@{Version}";
}
