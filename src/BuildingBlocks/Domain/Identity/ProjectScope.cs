namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Trusted tenant and project identity; verify membership before creating this value.</summary>
public sealed record ProjectScope(Guid OrganizationId, Guid ProjectId);
