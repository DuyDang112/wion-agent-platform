using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Versioned rule activity port.</summary>
public interface IBusinessRuleEvaluator
{
    /// <summary>Evaluate approved pure business rules or recorded activity; no LLM mutation authorization.</summary>
    Task<Result<RuleDecision>> EvaluateAsync(RuleRequest request, CancellationToken ct);
}
