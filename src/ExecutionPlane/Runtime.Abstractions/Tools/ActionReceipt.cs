using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Durable external action identity across retries and reruns.</summary>
public sealed record ActionReceipt(ProjectScope Scope, string ActionKey, string RequestHash, ActionState State, string? ExternalReference, ArtifactReference? Response);
