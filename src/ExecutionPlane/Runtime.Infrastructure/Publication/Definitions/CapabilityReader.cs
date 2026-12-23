using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Planning.Workflows;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class CapabilityReader
{
    internal static async Task<CapabilityDefinition?> ReadFunctionAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ProjectScope project, CompiledNode node, CancellationToken ct)
    {
        if (node is not { Type: "agent", FunctionVersionId: { } id, FunctionDigest: { } digest })
        {
            return null;
        }

        var capability = await ReadPublishedAsync(c, tx, project, id, digest, ct);
        return capability is not null && WorkflowPlanValidator.IsReadOnlyFunction(capability) ? capability : null;
    }

    internal static async Task<CapabilityDefinition?> ReadAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ProjectScope project, CompiledNode node, CancellationToken ct)
    {
        if (!node.IsExecutable || node.CapabilityVersionId is not { } id)
        {
            return null;
        }

        var value = await ReadPublishedAsync(c, tx, project, id, node.CapabilityDigest, ct);
        return value is not null && WorkflowPlanValidator.MatchesCapability(node, value) ? value : null;
    }

    internal static async Task<CapabilityDefinition?> ReadPublishedAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ProjectScope project, Guid id, string? digest, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, project, Guid.Empty, """
            SELECT canonical_json,digest FROM execution.published_versions
            WHERE org=@org AND project=@project AND version_id=@id AND kind='capability'
            """, ("id", id));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct))
        {
            return null;
        }

        return row.GetString(1) == digest ? DecodePublished(id, digest, row.GetString(0)) : null;
    }

    internal static CapabilityDefinition? DecodePublished(Guid id, string? digest, string raw)
    {
        if (DefinitionContent.Digest(raw) != digest || DefinitionContent.Id(raw) != id)
        {
            return null;
        }

        try
        {
            var value = JsonSerializer.Deserialize<CapabilityDefinition>(raw);
            return value is not null && DefinitionContent.Encode(value) == raw ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
