using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Temporal;

/// <summary>Pure interpreter decision logic; no DB, time, random, HTTP or SDK outside recorded workflow context.</summary>
public interface IGraphPlanner
{
    /// <summary>Return deterministically sorted runnable node IDs; respect join, routes and bounded loops.</summary>
    Result<IReadOnlyList<string>> GetReadySteps(string pinnedGraphJson, GraphCheckpoint checkpoint);
}
