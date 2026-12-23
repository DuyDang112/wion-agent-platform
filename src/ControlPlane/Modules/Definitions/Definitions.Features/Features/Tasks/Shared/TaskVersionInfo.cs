namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record TaskVersionInfo(
    Guid TaskId,
    Guid VersionId,
    string Digest,
    string Reference,
    string Kind,
    bool Enabled,
    long PermissionRevision);
