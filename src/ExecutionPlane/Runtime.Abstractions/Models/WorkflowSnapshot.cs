using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Engine observation for projection recovery; not business outcome.</summary>
public sealed record WorkflowSnapshot(WorkflowHandle Handle, RunStatus Status, long Revision, DateTimeOffset AsOf);
