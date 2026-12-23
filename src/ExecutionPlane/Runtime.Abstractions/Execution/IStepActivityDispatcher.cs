using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Activity-side graph node dispatcher.</summary>
public interface IStepActivityDispatcher
{
    /// <summary>Resolve pinned version and route to agent/tool/rule/eval; journal and dedupe step result.</summary>
    Task<Result<StepResult>> ExecuteAsync(StepInvocation invocation, CancellationToken ct);
}
