using System.Text.Json;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Bounded string equality, no expression execution or raw data in Temporal history.</summary>
public static class ConditionEvaluator
{
    public static string? Select(CompiledNode node, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty(node.Field!, out var field) ||
                field.ValueKind != JsonValueKind.String) return null;
            var value = field.GetString();
            return node.Cases.SingleOrDefault(x => x.Value == value)?.Target ?? node.Default;
        }
        catch (JsonException) { return null; }
    }
}
