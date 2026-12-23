using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Small recorded activity result; large content by reference.</summary>
public sealed record StepResult(string Status, ArtifactReference? Output, string? Route, string? ErrorCode);
