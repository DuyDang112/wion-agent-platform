using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Only a scope-authorized reader can produce these items. JSON remains untrusted task data.</summary>
public sealed record AgentEvidence(string Id, string Kind, ArtifactReference Reference, string Json);
public sealed record AgentContextSnapshot(IReadOnlyList<AgentEvidence> Items)
{
    public static readonly AgentContextSnapshot Empty = new([]);
    public string Encode() => JsonSerializer.Serialize(Items.Select(x => new
    {
        x.Id, x.Kind, Digest = x.Reference.Sha256, Data = JsonSerializer.Deserialize<JsonElement>(x.Json)
    }));
}

public sealed record PinnedAgentFunction(Guid VersionId, string Handler, string InputSchema, string OutputSchema);

public static class AgentFunctionIntent
{
    public const string Name = "lookup_order";
    public const string Json = """{"tool":"lookup_order"}""";
    public static bool IsValid(string json)
    {
        if (!JsonPayload.IsValid(json)) return false;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == 1 &&
            root.TryGetProperty("tool", out var value) && value.ValueKind == JsonValueKind.String &&
            value.GetString() == Name;
    }
}
