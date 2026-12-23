using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Persist remote identity before polling; map only authenticated callbacks.</summary>
public sealed record RemoteTaskReference(ProjectScope Scope, Guid RunId, string StepKey, Guid RemoteAgentVersionId, string TaskId, string? ContextId);
