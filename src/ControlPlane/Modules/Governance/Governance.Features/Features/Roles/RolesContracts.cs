namespace WionAgent.ControlPlane.Governance.Features;

public sealed record SetProjectRole(
    string Name,
    string[] Permissions,
    long ExpectedRevision);

public sealed record ProjectRole(
    Guid Id,
    string Name,
    string[] Permissions,
    long Revision);

public sealed record RoleBinding(
    string Subject,
    Guid? RoleId);
