using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Pinned input and limits; child scope inherits budget and policy.</summary>
public sealed record AgentRequest(ExecutionScope Scope, Guid AgentVersionId, ArtifactReference Input, Guid BudgetAccountId, int DelegationDepth, bool SideEffectsDisabled);
