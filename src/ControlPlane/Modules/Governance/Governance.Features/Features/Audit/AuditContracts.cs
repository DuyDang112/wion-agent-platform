namespace WionAgent.ControlPlane.Governance.Features;

public sealed record AuditEntry(
    Guid Id,
    string Actor,
    string Action,
    Guid TargetId,
    long? Revision,
    DateTimeOffset CreatedAt);
