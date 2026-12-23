using System.Text.Json.Serialization;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Abstractions;

public sealed record TaskExecutionRequest(ExecutionScope Scope, Guid TaskVersionId, ArtifactReference Input);

public sealed record TaskExecutionResult(ArtifactReference Output)
{
    [JsonIgnore]
    public string? PureOutputJson
    {
        get; init;
    }

    public override string ToString() => $"TaskExecutionResult {{ Output = {Output} }}";
}

public sealed record PinnedTaskDefinition(Guid VersionId, string Digest, TaskKind Kind, CapabilityDefinition Capability,
    ArtifactReference PreparedInput);

/// <summary>
/// Executes the exact input already checked against the pinned schema by the preparing activity.
/// </summary>
public interface ITaskExecutor
{
    Task<Result<TaskExecutionResult>> ExecuteAsync(
        PreparedTask task,
        CancellationToken ct);
}
