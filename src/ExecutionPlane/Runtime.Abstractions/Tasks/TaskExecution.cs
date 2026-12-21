using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Abstractions;

public sealed record TaskExecutionRequest(ExecutionScope Scope, Guid TaskVersionId, ArtifactReference Input);

public sealed record TaskExecutionResult(ArtifactReference Output);

public sealed record PinnedTaskDefinition(Guid VersionId, string Digest, TaskKind Kind, CapabilityDefinition Capability,
    ArtifactReference PreparedInput);

public interface ITaskRuntime
{
    Task<Result<TaskExecutionResult>> ExecuteAsync(TaskExecutionRequest request, CancellationToken ct);
}

public interface IPinnedTaskReader
{
    Task<Result<PinnedTaskDefinition>> GetAsync(ExecutionScope scope, Guid taskVersionId, CancellationToken ct);
}

/// <summary>Registered by trusted composition. Receives the exact input already checked against the pinned schema.</summary>
public interface ITaskExecutor
{
    Task<Result<TaskExecutionResult>> ExecuteAsync(
        PinnedTaskDefinition task, TaskExecutionRequest request, string input, CancellationToken ct);
}
