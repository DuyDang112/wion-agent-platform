using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Versioned evaluator and stable evaluation key.</summary>
public sealed record EvaluationRequest(ExecutionScope Scope, Guid EvaluatorVersionId, ArtifactReference Input, ArtifactReference Output, Guid? DatasetVersionId, string EvaluationKey);
