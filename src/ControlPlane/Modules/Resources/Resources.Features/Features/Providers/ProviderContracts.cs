namespace WionAgent.ControlPlane.Resources.Features;

public sealed record OrganizationProviderChange(
    long ExpectedRevision,
    bool Enabled,
    string? ApiKey)
{
    public override string ToString() => $"Provider change revision={ExpectedRevision} [redacted]";
}

public sealed record OrganizationProviderInfo(
    string Provider,
    long Revision,
    bool Enabled,
    bool HasCredential);
