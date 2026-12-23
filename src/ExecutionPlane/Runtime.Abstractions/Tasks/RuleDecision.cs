using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Business rule result; model evidence is not authorization.</summary>
public sealed record RuleDecision(string Route, ArtifactReference? Evidence);
