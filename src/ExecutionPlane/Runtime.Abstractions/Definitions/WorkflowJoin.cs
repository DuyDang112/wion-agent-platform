using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Explicit predecessors; v1 supports all-join.</summary>
public sealed record WorkflowJoin(string Mode, IReadOnlyList<string> From);
