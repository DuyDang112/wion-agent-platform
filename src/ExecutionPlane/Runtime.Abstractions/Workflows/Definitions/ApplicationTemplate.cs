using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Application authoring template; publish resolves exact dependency closure.</summary>
public sealed record ApplicationTemplate(string Name, IReadOnlyDictionary<string, string> Entrypoints, IReadOnlyList<string> Dependencies, decimal MaxCostUsdPerRun, bool AllowWriteTools, IReadOnlyList<string> Metrics);
