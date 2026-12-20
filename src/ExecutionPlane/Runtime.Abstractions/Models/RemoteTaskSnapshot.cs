using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Remote protocol status normalized by adapter; terminal states must not regress.</summary>
public sealed record RemoteTaskSnapshot(RemoteTaskReference Task, string Status, ArtifactReference? Output, string? ErrorCode, long? Sequence);
