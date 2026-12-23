using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Restricted expression over typed fields, one optional default route.</summary>
public sealed record WorkflowRoute(string? When, string Next, bool Otherwise);
