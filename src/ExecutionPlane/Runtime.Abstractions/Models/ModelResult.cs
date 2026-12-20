using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Validated output; usage can be incomplete or unknown.</summary>
public sealed record ModelResult(ArtifactReference Output, string? ProviderRequestId, UsageMeasurement Usage);
