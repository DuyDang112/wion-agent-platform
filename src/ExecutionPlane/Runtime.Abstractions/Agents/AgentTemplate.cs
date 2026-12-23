using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Authoring model; publication resolves aliases into immutable references.</summary>
public sealed record AgentTemplate(string Name, int Version, string Runtime, string ModelReference, string Instructions, string InputSchemaReference, string OutputSchemaReference, IReadOnlyList<string> ToolReferences, ExecutionLimits Limits, string PolicyReference);
