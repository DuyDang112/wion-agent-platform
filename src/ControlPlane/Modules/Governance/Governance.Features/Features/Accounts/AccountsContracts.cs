namespace WionAgent.ControlPlane.Governance.Features;

public sealed record CreateServiceAccount(
    Guid Id,
    string Name,
    Guid RoleId,
    int LifetimeDays);

public sealed record RotateServiceAccount(
    long ExpectedRevision,
    int LifetimeDays);

public sealed record ServiceAccountInfo(
    Guid Id,
    string Name,
    Guid RoleId,
    long Revision,
    bool Enabled,
    DateTimeOffset ExpiresAt);

public sealed record IssuedServiceAccount(
    ServiceAccountInfo Account,
    string Token)
{
    public override string ToString() => $"ServiceAccount {Account.Id} [redacted]";
}
