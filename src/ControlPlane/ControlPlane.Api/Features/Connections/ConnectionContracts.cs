using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

public sealed record PublishHttpOperation(Guid ConnectionVersionId, HttpOperationDefinition Operation);
public sealed record HttpConnectionYamlImport(string ConnectionYaml);
public sealed record SetHttpConnectionState(long ExpectedRevision, bool Enabled);
public sealed record RotateHttpCredential(Guid ConnectionVersionId, long ExpectedRevision, string? Secret, string? ClientId = null);

public sealed record HttpConnectionPublication(Guid ConnectionId, Guid ConnectionVersionId, string Digest, long Revision);
public sealed record HttpOperationPublication(Guid VersionId, string Digest);
public sealed record HttpConnectionSummary(Guid Id, string Name, bool Enabled, long Revision, bool HasCredential);
