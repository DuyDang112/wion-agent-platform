namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Stable validated principal identity; never use a display name for authorization.</summary>
public sealed record ActorIdentity(string Issuer, string Subject, bool IsService);
