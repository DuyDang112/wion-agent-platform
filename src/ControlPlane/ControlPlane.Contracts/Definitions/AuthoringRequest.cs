using System.Text.Json.Serialization;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Contracts.Definitions;

public sealed record DraftPin(
    Guid Id,
    long Revision);

public sealed record AuthoringRequest
{
    public WorkflowDefinition? Workflow
    {
        get; init;
    }

    public CapabilityDefinition[] Agents { get; init; } = [];

    public DraftPin[] AgentDrafts { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TaskVersionPin[]? TaskVersions
    {
        get; init;
    }

    public string? Provider
    {
        get; init;
    }

    public Guid? ModelVersionId
    {
        get; init;
    }
}

public sealed record TaskVersionPin(
    Guid VersionId,
    string Digest);
