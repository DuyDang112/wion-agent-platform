using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Marker for internal read requests (not HTTP DTOs).</summary>
public interface IQuery<TResult>
{
}
