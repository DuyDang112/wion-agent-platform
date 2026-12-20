using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Quality evaluation port.</summary>
public interface IAgentEvaluator
{
    /// <summary>Use pinned rubric/evaluator; report abstention and budget failure explicitly.</summary>
    Task<Result<EvaluationResult>> EvaluateAsync(EvaluationRequest request, CancellationToken ct);
}
