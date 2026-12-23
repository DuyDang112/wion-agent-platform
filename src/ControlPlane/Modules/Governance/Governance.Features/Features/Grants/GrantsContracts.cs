namespace WionAgent.ControlPlane.Governance.Features;

public sealed record SetTaskPermission(
    long ExpectedRevision,
    bool Enabled);

public sealed record SetMcpPermission(
    bool Enabled,
    long ExpectedRevision);

public sealed record SetHttpConnectionState(
    long ExpectedRevision,
    bool Enabled);

internal sealed record RevisionResponse(long Revision);
