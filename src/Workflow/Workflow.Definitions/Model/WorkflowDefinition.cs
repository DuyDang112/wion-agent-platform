namespace WionAgent.Workflow.Definitions;

/// <summary>Authoring contract shared by YAML, C# and future UI JSON. No runtime or SDK dependency.</summary>
public sealed record WorkflowDefinition
{
    public string ApiVersion { get; init; } = "wionagent.io/v1";
    public string Name { get; init; } = "";
    public int Version { get; init; } = 1;
    public string Entrypoint { get; init; } = "";
    public string InputSchema { get; init; } = "";
    public int MaxModelCalls { get; init; } = 1;
    public decimal MaxCostUsd { get; init; } = 1m;
    public NodeDefinition[] Nodes { get; init; } = [];
}

public sealed record NodeDefinition
{
    public string Id { get; init; } = "";
    public string Type { get; init; } = "";
    public string InputFrom { get; init; } = "input";
    public string? Uses { get; init; }
    public string? Next { get; init; }
    public string? Field { get; init; }
    public BranchDefinition[] Cases { get; init; } = [];
    public string? Default { get; init; }
    public string? Outcome { get; init; }
    public string[]? Branches { get; init; }
    public FieldMapping[]? Mappings { get; init; }
    public string? OutputSchema { get; init; }
    public int? ApprovalTimeoutSeconds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? MemoryFrom { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ConversationMemory { get; init; }
    public string? MutationApproval { get; init; }
    public int TimeoutSeconds { get; init; } = 30;
    public int MaxAttempts { get; init; } = 3;
}

public sealed record BranchDefinition
{
    public string Value { get; init; } = "";
    public string Target { get; init; } = "";
}

/// <summary>Simple typed copy; no arbitrary expressions or implicit coercion.</summary>
public sealed record FieldMapping
{
    public string Target { get; init; } = "";
    public string Source { get; init; } = "";
    public string Field { get; init; } = "";
}
