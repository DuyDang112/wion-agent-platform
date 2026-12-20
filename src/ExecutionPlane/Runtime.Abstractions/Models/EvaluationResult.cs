using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Null score/pass indicates missing evaluation, not successful or zero quality.</summary>
public sealed record EvaluationResult(string EvaluationKey, decimal? Score, bool? Passed, ArtifactReference? Evidence, string? ErrorCode);
