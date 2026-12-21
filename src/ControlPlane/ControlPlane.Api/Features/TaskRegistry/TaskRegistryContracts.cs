using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

public sealed record SaveTaskDraft(Guid Id, long ExpectedRevision, TaskDefinition Definition);
public sealed record TaskYamlImport(string TaskYaml);
public sealed record TaskVersionPin(Guid VersionId, string Digest);
public sealed record TaskPublication(Guid VersionId, string Digest, string Reference);
public sealed record SetTaskPermission(long ExpectedRevision, bool Enabled);
public sealed record TaskVersionInfo(Guid TaskId, Guid VersionId, string Digest, string Reference, string Kind,
    bool Enabled, long PermissionRevision);
