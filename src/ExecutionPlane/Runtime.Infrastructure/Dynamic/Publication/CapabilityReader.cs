using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class CapabilityReader
{
    internal static Task<CapabilityDefinition?> ReadFunctionAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ProjectScope project, CompiledNode node, CancellationToken ct) =>
        node is { Type: "agent", FunctionVersionId: not null, FunctionDigest: not null }
            ? ReadAsync(c, tx, project, node with
            {
                Type = "tool", CapabilityVersionId = node.FunctionVersionId,
                CapabilityDigest = node.FunctionDigest, MutationApproval = null
            }, ct)
            : Task.FromResult<CapabilityDefinition?>(null);

    internal static async Task<CapabilityDefinition?> ReadAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ProjectScope project, CompiledNode node, CancellationToken ct)
    {
        if (!node.IsExecutable || node.CapabilityVersionId is not { } id) return null;
        var value = await ReadPublishedAsync(c, tx, project, id, node.CapabilityDigest, ct);
        return value is not null && value.Kind == node.Type && value.ReadOnly == (node.MutationApproval is null) &&
            (node.TaskKind is null ? value.TaskSpec is null : TaskCompiler.CanonicalKind(value) == node.TaskKind) &&
            (value.ReadOnly || node.Type == "tool") ? value : null;
    }

    internal static async Task<CapabilityDefinition?> ReadPublishedAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ProjectScope project, Guid id, string? digest, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, project, Guid.Empty, """
            SELECT canonical_json,digest FROM execution.published_versions
            WHERE org=@org AND project=@project AND version_id=@id AND kind='capability'
            """, ("id", id));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        string raw = row.GetString(0);
        if (row.GetString(1) != digest || DefinitionContent.Digest(raw) != digest ||
            DefinitionContent.Id(raw) != id) return null;
        try
        {
            var value = JsonSerializer.Deserialize<CapabilityDefinition>(raw);
            return value is not null && DefinitionContent.Encode(value) == raw ? value : null;
        }
        catch (JsonException) { return null; }
    }
}
