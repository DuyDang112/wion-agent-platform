using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Exact action hash bound to evidence, policy version and request.</summary>
public sealed record ApprovalRequest(ExecutionScope Scope, Guid ApprovalId, string RequestHash, string RequiredRole, DateTimeOffset ExpiresAt, ArtifactReference Evidence);
