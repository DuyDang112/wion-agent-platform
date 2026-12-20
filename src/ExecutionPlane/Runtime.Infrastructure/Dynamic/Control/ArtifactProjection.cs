using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.BuildingBlocks.Domain;
using System.Text.Json;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal sealed class ArtifactProjection(ArtifactCrypto crypto)
{
    internal async Task<ArtifactReference> MapAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope scope,
        WorkflowStart start, CompiledNode node, CancellationToken ct)
    {
        var sources = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var result = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var mapping in node.Mappings!)
        {
            if (!sources.TryGetValue(mapping.Source, out var source))
            {
                var reference = await DynamicStepRows.ResolveInputAsync(c, tx, scope, start, mapping.Source, ct);
                if (reference is null) throw Reject();
                var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, reference.ArtifactId, ct);
                if (stored is null || stored.Value.Reference != reference) throw Reject();
                using var doc = JsonDocument.Parse(stored.Value.Json);
                source = doc.RootElement.Clone();
                sources.Add(mapping.Source, source);
            }
            if (source.ValueKind != JsonValueKind.Object || !source.TryGetProperty(mapping.Field, out var field))
                throw Reject();
            result.Add(mapping.Target, field);
        }

        var json = JsonSerializer.Serialize(result);
        if (!JsonPayload.IsValid(json) || !BoundedObjectSchema.Validate(json, node.OutputSchema!)) throw Reject();
        var output = JsonPayload.Reference(ExecutionIdentity.StepOutput(scope), json);
        var saved = await PostgresJsonArtifacts.PutAsync(crypto, c, tx, scope.Project, scope.RunId, output, "mapped_output", json, ct);
        return saved.IsSuccess ? saved.Value : throw Reject();
    }

    private static DynamicExecutionRejectedException Reject() => new("mapping_output_invalid");
}
