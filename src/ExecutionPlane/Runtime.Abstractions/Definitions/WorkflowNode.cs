using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Closed node types and typed limited expressions; no executable code.</summary>
public sealed record WorkflowNode(string Id, NodeKind Kind, string? Reference, IReadOnlyDictionary<string, string> InputBindings, IReadOnlyList<string> Next, IReadOnlyList<WorkflowRoute> Routes, WorkflowJoin? Join, string? Role, TimeSpan? ExpiresAfter, string? ReconcileReference, string? SideEffectMode, string? OutputBinding);
