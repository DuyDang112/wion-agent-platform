namespace WionAgent.Workflow.Definitions;

/// <summary>Explicit opt-in for v1.6. Immutable capability content, not runtime/user options.
/// Knowledge is curated non-sensitive text; personal cross-run memory is not enabled.</summary>
public sealed record AgentProfile
{
    public KnowledgeDocument[] Knowledge { get; init; } = [];
    public bool RequireCitation { get; init; }
    public bool AllowRunMemory { get; init; }
    public bool AllowConversationMemory { get; init; }
    public string? ReadOnlyFunction { get; init; }
}

public sealed record KnowledgeDocument
{
    public string Id { get; init; } = "";
    public int Version { get; init; } = 1;
    public string Text { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid VersionId => DefinitionContent.Id(DefinitionContent.Encode(this));
}
