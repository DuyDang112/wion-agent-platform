using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Core;

public interface IStepCompletion
{
    /// <summary>
    /// Verifies the current lease and exact result before atomically committing the step and graph progress.
    /// </summary>
    Task<Result<StepResult>> CompleteAsync(
        ExecutionScope scope,
        StepResult result,
        CancellationToken ct,
        PreparedTask? prepared,
        string? pureOutputJson);
}
