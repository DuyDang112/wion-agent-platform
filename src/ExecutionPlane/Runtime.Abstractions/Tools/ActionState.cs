using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>External mutation state; Failed requires evidence of no side effect.</summary>
public enum ActionState
{
    Pending,
    Confirmed,
    Unknown,
    Failed
}
