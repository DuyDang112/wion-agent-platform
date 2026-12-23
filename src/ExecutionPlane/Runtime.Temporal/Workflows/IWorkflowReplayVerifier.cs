using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Temporal;

/// <summary>Test-only deterministic replay adapter.</summary>
public interface IWorkflowReplayVerifier
{
    /// <summary>Replay recorded synthetic histories against compatible interpreter; fail on nondeterminism.</summary>
    Task<Result<Unit>> VerifyAsync(Stream recordedHistory, string interpreterVersion, CancellationToken ct);
}
