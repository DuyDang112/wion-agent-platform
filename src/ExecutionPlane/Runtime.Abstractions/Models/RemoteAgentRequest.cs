using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Stable A2A message identity; remote dedupe must be verified.</summary>
public sealed record RemoteAgentRequest(ExecutionScope Scope, Guid RemoteAgentVersionId, string MessageId, ArtifactReference Input, bool SideEffectsDisabled);
