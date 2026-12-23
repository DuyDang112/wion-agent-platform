using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace WionAgent.Workflow.Definitions;

/// <summary>Only routing metadata is returned to Temporal history. Capability instructions stay in storage.</summary>
public sealed record CompiledWorkflowPlan(
    string CompilerVersion, string Name, int Version, Guid WorkflowVersionId,
    string Entrypoint, string InputSchema, int MaxModelCalls, decimal MaxCostUsd,
    CompiledNode[] Nodes)
{
    public const string CurrentVersion = "dag-v5";
}

public sealed record CompiledNode(
    string Id, string Type, string InputFrom, Guid? CapabilityVersionId,
    string? CapabilityDigest, string? Next, string? Field, BranchDefinition[] Cases,
    string? Default, string? Outcome, int TimeoutSeconds, int MaxAttempts)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Branches
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FieldMapping[]? Mappings
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OutputSchema
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ApprovalTimeoutSeconds
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MutationApproval
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? MemoryFrom
    {
        get; init;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ConversationMemory
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? FunctionVersionId
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FunctionDigest
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TaskKind? TaskKind
    {
        get; init;
    }
    [JsonIgnore]
    public bool ProducesOutput => IsExecutable || Type is "map" or "join";
    public bool IsExecutable => Type is "agent" or "task";
    [JsonIgnore]
    public bool InvokesTool => Type == "task" && TaskKind is
        (Definitions.TaskKind.Http or Definitions.TaskKind.Mcp or Definitions.TaskKind.RegisteredTool);
}

public static class DefinitionContent
{
    public static string Encode<T>(T value) => JsonSerializer.Serialize(value);
    public static string Digest(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    public static Guid Id(string content) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(content)).AsSpan(0, 16));

    public static (Guid Id, string Digest) Pin(CapabilityDefinition value)
    {
        var content = Encode(value);
        return (Id(content), Digest(content));
    }
}
