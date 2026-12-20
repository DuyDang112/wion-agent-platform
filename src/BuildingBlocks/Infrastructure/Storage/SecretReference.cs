using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Secret alias and optional non-secret version; no plaintext.</summary>
public sealed record SecretReference(string Alias, string? Version);
