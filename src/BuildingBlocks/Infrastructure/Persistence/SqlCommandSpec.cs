using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Parameterized SQL only; never concatenate untrusted values.</summary>
public sealed record SqlCommandSpec(string CommandText, IReadOnlyDictionary<string, object?> Parameters);
