using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Start outbox payload; stable logical run ID used for engine ID.</summary>
public sealed record WorkflowStart(ProjectScope Scope, Guid RunId, Guid DeploymentId, ArtifactReference Input, string? BusinessRef, TraceContext Trace)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dynamic
    {
        get; init;
    }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkflowType
    {
        get; init;
    }
}
