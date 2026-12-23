using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Workflow arbitrates first valid decision against timer; submitted time is not engine order.</summary>
public sealed record ApprovalDecision(Guid CommandId, Guid ApprovalId, ActorIdentity Actor, string RequestHash, bool Approved, DateTimeOffset SubmittedAt);
