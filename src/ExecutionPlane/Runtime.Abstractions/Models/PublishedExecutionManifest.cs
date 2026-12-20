using System.Text.Json.Serialization;
using WionAgent.Workflow.Definitions;
using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

/// <summary>Immutable version references only. Hash the canonical serialized manifest and each dependency independently.</summary>
public sealed record PublishedExecutionManifest(Guid DeploymentId, Guid AgentVersionId, string AgentDigest,
    Guid ModelVersionId, string ModelDigest, Guid ToolVersionId, string ToolDigest,
    Guid PolicyVersionId, string PolicyDigest, Guid PriceVersionId, string PriceDigest,
    string WorkflowType, string WorkflowQueue, bool SideEffectsDisabled)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompiledWorkflowPlan? Plan { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentModelPin[]? AgentModels { get; init; }
}
public sealed record AgentModelPin(string StepKey, Guid ModelVersionId, string ModelDigest, Guid PriceVersionId, string PriceDigest);
public sealed record PublishedAgentSpec(string Instruction, string InputSchema, string OutputSchema);
public sealed record PublishedModelSpec(string Provider, string Model, int MaxOutputTokens, Guid PriceVersionId);
public sealed record PublishedPolicySpec(bool AllowWriteTools, bool ContentCapture, int MaxDelegationDepth, int MaxModelCalls, bool AllowAgentTools, bool PersistentMemory);
public sealed record PublishedToolSpec(string Name, bool ReadOnly, string InputJson, string OutputJson);
public sealed record PublishedExecutionSnapshot(PublishedExecutionManifest Manifest, string Digest,
    PublishedAgentSpec Agent, PublishedModelSpec Model, PublishedPolicySpec Policy, PublishedToolSpec Tool, ModelCostQuote Price)
{
    public IReadOnlyDictionary<string, AgentModelSnapshot> StepModels { get; init; } =
        new Dictionary<string, AgentModelSnapshot>();

    public PublishedExecutionSnapshot ForStep(string step) =>
        StepModels.TryGetValue(step, out var selected) ? this with
        {
            Manifest = Manifest with { ModelVersionId = selected.Pin.ModelVersionId, ModelDigest = selected.Pin.ModelDigest,
                PriceVersionId = selected.Pin.PriceVersionId, PriceDigest = selected.Pin.PriceDigest },
            Model = selected.Model,
            Price = selected.Price
        } : this;

    public IEnumerable<PublishedExecutionSnapshot> AgentRoutes() =>
        (Manifest.Plan?.Nodes.Where(x => x.Type == "agent").Select(x => ForStep(x.Id)) ?? [this])
        .DefaultIfEmpty(this).DistinctBy(x => x.Manifest.ModelVersionId).OrderBy(x => x.Manifest.ModelVersionId);
}
public sealed record AgentModelSnapshot(AgentModelPin Pin, PublishedModelSpec Model, ModelCostQuote Price);
