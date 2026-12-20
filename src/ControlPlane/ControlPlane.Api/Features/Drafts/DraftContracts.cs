using System.Text.Json;
using System.Text.Json.Serialization;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

public sealed record WorkflowDraftWrite(Guid Id, long ExpectedRevision, AuthoringRequest Definition);
public sealed record AgentDraftWrite(Guid Id, long ExpectedRevision, CapabilityDefinition Definition);
public sealed record RevisionRequest(long ExpectedRevision);
public sealed record DraftSummary(Guid Id, string Kind, string Name, long Revision, bool Archived,
    Guid? PublishedDeployment, long? PublishedRevision, DateTimeOffset UpdatedAt);
public sealed record DraftDetail(DraftSummary Draft, JsonElement Definition);

internal static class DraftJson
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 32
    };
    internal static DraftSummary Summary(DraftRow row) => new(row.Id, row.Kind, row.Name, row.Revision, row.Archived,
        row.PublishedDeployment, row.PublishedRevision, row.UpdatedAt);
}
