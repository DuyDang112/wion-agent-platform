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
    internal async Task<ArtifactReference> MapAsync(
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        WorkflowStart start,
        CompiledNode node,
        IReadOnlyDictionary<string, ArtifactReference>? branchOutputs,
        CancellationToken ct)
    {
        var mappings = node.Mappings!;
        var sourceIds = mappings.Select(mapping => mapping.Source).Distinct(StringComparer.Ordinal).ToArray();
        var sources = await ReadSourcesAsync(c, tx, scope, start, sourceIds, branchOutputs, ct);
        var result = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var mapping in mappings)
        {
            var source = sources[mapping.Source];
            if (source.ValueKind != JsonValueKind.Object || !source.TryGetProperty(mapping.Field, out var field))
            {
                throw Reject();
            }

            result.Add(mapping.Target, field);
        }

        var json = JsonSerializer.Serialize(result);
        if (!JsonPayload.IsValid(json) || !BoundedObjectSchema.Validate(json, node.OutputSchema!))
        {
            throw Reject();
        }

        var output = JsonPayload.Reference(ExecutionIdentity.StepOutput(scope), json);
        var saved = await PostgresJsonArtifacts.PutAsync(crypto, c, tx, scope.Project, scope.RunId, output, "mapped_output", json, ct);
        return saved.IsSuccess ? saved.Value : throw Reject();
    }

    private async Task<Dictionary<string, JsonElement>> ReadSourcesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        WorkflowStart start,
        string[] sourceIds,
        IReadOnlyDictionary<string, ArtifactReference>? branchOutputs,
        CancellationToken ct)
    {
        var predecessorIds = sourceIds
            .Where(id => id != "input" && branchOutputs?.ContainsKey(id) != true)
            .ToArray();
        var predecessors = predecessorIds.Length == 0
            ? new Dictionary<string, StepRow>(StringComparer.Ordinal)
            : await DynamicStepRows.ReadBatchAsync(connection, transaction, scope, predecessorIds, ct);
        var references = new Dictionary<string, ArtifactReference>(StringComparer.Ordinal);
        foreach (var source in sourceIds)
        {
            if (source == "input")
            {
                references.Add(source, start.Input);
            }
            else if (branchOutputs?.TryGetValue(source, out var branchOutput) == true)
            {
                references.Add(source, branchOutput);
            }
            else if (predecessors.TryGetValue(source, out var predecessor) &&
                     predecessor is { State: "completed", Result.Output: { } output })
            {
                references.Add(source, output);
            }
            else
            {
                throw Reject();
            }
        }

        var artifactIds = references.Values.Select(reference => reference.ArtifactId).Distinct().ToArray();
        var artifacts = await PostgresJsonArtifacts.ReadBatchAsync(crypto, connection, transaction, scope, artifactIds, ct);
        var sources = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (source, reference) in references)
        {
            if (!artifacts.TryGetValue(reference.ArtifactId, out var stored) || stored.Reference != reference)
            {
                throw Reject();
            }

            using var document = JsonDocument.Parse(stored.Json);
            sources.Add(source, document.RootElement.Clone());
        }

        return sources;
    }

    private static DynamicExecutionRejectedException Reject() => new("mapping_output_invalid");
}
