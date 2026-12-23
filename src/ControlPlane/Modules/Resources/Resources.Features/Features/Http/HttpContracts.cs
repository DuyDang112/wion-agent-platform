using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed record PublishHttpOperation(
    Guid ConnectionVersionId,
    HttpOperationDefinition Operation);

public sealed record HttpConnectionYamlImport(string ConnectionYaml);

public sealed record RotateHttpCredential(
    Guid ConnectionVersionId,
    long ExpectedRevision,
    string? Secret,
    string? ClientId = null)
{
    public override string ToString() => $"Rotate HTTP credential revision={ExpectedRevision} [redacted]";
}

public sealed record HttpConnectionPublication(
    Guid ConnectionId,
    Guid ConnectionVersionId,
    string Digest,
    long Revision);

public sealed record HttpOperationPublication(
    Guid VersionId,
    string Digest);

public sealed record HttpConnectionSummary(
    Guid Id,
    string Name,
    bool Enabled,
    long Revision,
    bool HasCredential);

public sealed record HttpConnectionVersionMetadata(
    Guid VersionId,
    int Version,
    string Digest,
    string Origin,
    string AuthenticationType);

public sealed record HttpConnectionVersionsPage(
    HttpConnectionSummary Connection,
    Guid? CredentialVersionId,
    HttpConnectionVersionMetadata[] Versions,
    bool HasMore);

public sealed record HttpOperationVersionMetadata(
    Guid VersionId,
    string Name,
    int Version,
    string Digest);

public sealed record HttpOperationVersionsPage(
    HttpOperationVersionMetadata[] Operations,
    bool HasMore);

internal sealed record ResourceRevisionResponse(long Revision);
