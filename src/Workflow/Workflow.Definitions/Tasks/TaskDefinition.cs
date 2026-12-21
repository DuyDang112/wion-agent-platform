using System.Text.Json;
using System.Text.Json.Serialization;

namespace WionAgent.Workflow.Definitions;

/// <summary>Tenant-authored task document. References have an explicit name and positive version.</summary>
public sealed record TaskDefinition
{
    public const string Version1 = "wionagent.io/task/v1";
    public string ApiVersion { get; init; } = "";
    public string Name { get; init; } = "";
    public int Version { get; init; }
    public string Kind { get; init; } = "";
    public string InputSchema { get; init; } = "";
    public string OutputSchema { get; init; } = "";
    public TaskDefinitionSpec Spec { get; init; } = new();
    public TaskAgentExposure? AgentExposure { get; init; }

    [JsonIgnore]
    public string Reference => $"{Name}@{Version.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
}

public sealed record TaskAgentExposure
{
    public bool Enabled { get; init; }
}

/// <summary>The selected task kind determines which fields may appear under spec.</summary>
public sealed record TaskDefinitionSpec
{
    public string? ConnectionRef { get; init; }
    public string? OperationRef { get; init; }
    public Dictionary<string, string>? PathParameters { get; init; }
    public Dictionary<string, string>? QueryParameters { get; init; }
    public Dictionary<string, string>? BodyFields { get; init; }
    public string? ToolRef { get; init; }
    public TaskExpression? Expression { get; init; }
    public Dictionary<string, string>? CopyFields { get; init; }
    public Dictionary<string, JsonElement>? OnTrue { get; init; }
    public Dictionary<string, JsonElement>? OnFalse { get; init; }
}
