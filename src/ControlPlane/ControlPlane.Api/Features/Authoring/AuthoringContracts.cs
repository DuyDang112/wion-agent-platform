using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

public sealed record DraftPin(Guid Id, long Revision);
public sealed record AuthoringRequest
{
    public WorkflowDefinition? Workflow { get; init; }
    public CapabilityDefinition[] Agents { get; init; } = [];
    public DraftPin[] AgentDrafts { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TaskVersionPin[]? TaskVersions { get; init; }
    public string? Provider { get; init; }
    public Guid? ModelVersionId { get; init; }
}
public sealed record YamlImportRequest(string WorkflowYaml, string[] AgentYaml, string Provider = "mock",
    TaskVersionPin[]? TaskVersions = null);
public sealed record CompilationPreview(Guid WorkflowVersionId, string CompilerVersion, int Nodes, int ModelCallLimit, decimal BudgetLimit);
public sealed record PublicationResult(Guid DeploymentId);
