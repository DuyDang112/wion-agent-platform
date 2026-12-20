using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Explicit bounded context assembly with ACL and provenance.</summary>
public sealed record ContextRequest(ExecutionScope Scope, Guid AgentVersionId, ArtifactReference Input, int TokenBudget);
