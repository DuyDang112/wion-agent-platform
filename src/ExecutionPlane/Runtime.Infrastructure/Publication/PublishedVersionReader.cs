using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning.Workflows;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Scoped lookup and canonical content checks for immutable version rows.</summary>
internal sealed class PublishedVersionReader(NpgsqlConnection connection, NpgsqlTransaction? transaction, ProjectScope scope)
{
    internal async Task<Dictionary<Guid, Row>?> ReadAsync(
        IReadOnlyList<Pin> references,
        CancellationToken ct)
    {
        var ids = references.Select(pin => pin.Id).Distinct().ToArray();
        var rows = new Dictionary<Guid, Row>();
        await using (var command = Db.Command(connection, transaction, scope, Guid.Empty, """
            SELECT version_id,kind,digest,canonical_json FROM execution.published_versions
            WHERE org=@org AND project=@project AND version_id=ANY(@ids)
            """, ("ids", ids)))
        await using (var row = await command.ExecuteReaderAsync(ct))
        {
            while (await row.ReadAsync(ct))
            {
                rows.Add(row.GetGuid(0), new(row.GetString(1), row.GetString(2), row.GetString(3)));
            }
        }

        return rows.Count == ids.Length &&
            rows.Values.All(row => PublishedCatalog.Digest(row.Json) == row.Digest) &&
            references.All(pin => rows.TryGetValue(pin.Id, out var row) && row.Kind == pin.Kind && row.Digest == pin.Digest)
            ? rows : null;
    }

    internal static void AddWorkflowPins(CompiledWorkflowPlan plan, List<Pin> pins)
    {
        var raw = DefinitionContent.Encode(plan);
        pins.Add(new(plan.WorkflowVersionId, "workflow", DefinitionContent.Digest(raw)));
        foreach (var node in plan.Nodes.Where(node => node.IsExecutable))
        {
            pins.Add(new(node.CapabilityVersionId!.Value, "capability", node.CapabilityDigest!));
            if (node.FunctionVersionId is { } function)
            {
                pins.Add(new(function, "capability", node.FunctionDigest!));
            }
        }
    }

    internal async Task<bool> VerifyWorkflowPinsAsync(
        CompiledWorkflowPlan plan,
        Dictionary<Guid, Row> rows,
        CancellationToken ct)
    {
        if (rows[plan.WorkflowVersionId].Json != DefinitionContent.Encode(plan))
        {
            return false;
        }

        List<HttpTaskSpec> operations = [];
        foreach (var node in plan.Nodes.Where(node => node.IsExecutable))
        {
            var capability = ReadCapability(rows, node.CapabilityVersionId!.Value);
            if (capability is null || !WorkflowPlanValidator.MatchesCapability(node, capability))
            {
                return false;
            }

            if (node.FunctionVersionId is { } functionId &&
                (ReadCapability(rows, functionId) is not { } function ||
                 !WorkflowPlanValidator.IsReadOnlyFunction(function) ||
                 function.Reference != capability.AgentProfile?.ReadOnlyFunction))
            {
                return false;
            }

            if (capability.TaskSpec?.Http is { } operation)
            {
                operations.Add(operation);
            }
        }

        return await DeclarativeTaskStore.VerifyOperationPinsAsync(connection, transaction, scope, operations, ct);
    }

    private static CapabilityDefinition? ReadCapability(Dictionary<Guid, Row> rows, Guid id)
    {
        var row = rows[id];
        return CapabilityReader.DecodePublished(id, row.Digest, row.Json);
    }

    internal readonly record struct Pin(Guid Id, string Kind, string Digest);

    internal sealed record Row(string Kind, string Digest, string Json)
    {
        internal T Parse<T>() where T : class
        {
            var value = JsonSerializer.Deserialize<T>(Json);
            return value is not null && PublishedCatalog.Encode(value) == Json ? value : throw new JsonException();
        }
    }
}
