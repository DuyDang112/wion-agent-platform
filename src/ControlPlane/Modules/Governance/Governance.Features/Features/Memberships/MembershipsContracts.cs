namespace WionAgent.ControlPlane.Governance.Features;

public sealed record SetMembership(
    string Subject,
    string? Role);

public sealed record MembershipEntry(
    string Subject,
    string Role);
