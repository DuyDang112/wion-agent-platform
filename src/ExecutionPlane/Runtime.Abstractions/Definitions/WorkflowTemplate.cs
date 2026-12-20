using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Validated typed graph; interpreter consumes pinned canonical version.</summary>
public sealed record WorkflowTemplate(string Name, int Version, string InputSchemaReference, string OutputSchemaReference, string Start, IReadOnlyList<WorkflowNode> Nodes, ExecutionLimits Limits);
