using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions.Execution;

public sealed record WorkflowExecutionResult(Guid RunId, string Status, ArtifactReference? Output, string? ErrorCode)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Outcome { get; init; }
}
