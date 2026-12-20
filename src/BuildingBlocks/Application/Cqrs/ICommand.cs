using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Marker for internal commands (not HTTP DTOs).</summary>
public interface ICommand<TResult>
{
}
