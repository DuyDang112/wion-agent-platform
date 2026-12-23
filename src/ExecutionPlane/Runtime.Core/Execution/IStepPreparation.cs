using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Core;

public sealed record PreparedStep(
    CompiledNode Node,
    ArtifactReference Input,
    StepResult? Existing,
    Result<PreparedTask>? Task = null);

public interface IStepPreparation
{
    /// <summary>
    /// Checks the live activity and returns either a committed receipt or a prepared attempt.
    /// </summary>
    Task<Result<PreparedStep>> PrepareAsync(
        DynamicNodeRequest request,
        ExecutionScope scope,
        CancellationToken ct);
}
