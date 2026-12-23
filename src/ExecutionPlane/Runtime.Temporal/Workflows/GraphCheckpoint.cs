using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Temporal;

/// <summary>Bounded deterministic workflow state carried on Continue-As-New; no unbounded payload.</summary>
public sealed record GraphCheckpoint(Guid RunId, string InterpreterVersion, IReadOnlyList<string> CompletedStepKeys, IReadOnlyList<Guid> ProcessedCommandIds, string StateJson);
