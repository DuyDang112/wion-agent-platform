using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Injectable wall clock outside deterministic workflow code.</summary>
public interface IClock
{
    /// <summary>Return UTC instant; forbidden inside Temporal replay.</summary>
    DateTimeOffset UtcNow();
}
