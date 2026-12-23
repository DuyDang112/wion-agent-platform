using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;

namespace WionAgent.Runtime.Infrastructure;

internal static class AgentKnowledgeAccess
{
    internal static async Task<bool> AllowsContextAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ExecutionScope scope, CompiledWorkflowPlan plan, CompiledNode node, CancellationToken ct)
    {
        var pending = new Stack<CompiledNode>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        pending.Push(node);
        while (pending.TryPop(out var current))
        {
            if (!seen.Add(current.Id)) continue;
            if (current.Type == "agent")
            {
                var capability = await CapabilityReader.ReadAsync(c, tx, scope.Project, current, ct);
                if (capability is null) return false;
                foreach (var doc in capability.AgentProfile?.Knowledge ?? [])
                    if (!await AllowsAsync(c, tx, scope, doc, ct)) return false;
            }
            // Include transitive explicit memory and task lineage; mapped inputs may depend on multiple sources.
            var dependencies = (current.MemoryFrom ?? []).Concat(current.Mappings?.Select(x => x.Source) ?? [])
                .Append(current.InputFrom).Where(x => x != "input");
            foreach (var source in dependencies)
            {
                var parent = DynamicExecution.Node(plan, source);
                if (parent is null) return false;
                pending.Push(parent);
            }
        }
        return true;
    }

    internal static async Task<bool> AllowsAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ExecutionScope scope, KnowledgeDocument document, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT EXISTS(SELECT 1 FROM execution.knowledge_access a JOIN execution.published_versions v
                  ON v.org=a.org AND v.project=a.project AND v.version_id=a.document_version
                WHERE a.org=@org AND a.project=@project AND a.deployment_id=@deployment
                  AND a.document_version=@document AND a.digest=@digest AND a.enabled
                  AND v.kind='knowledge' AND v.digest=@digest AND v.canonical_json=@json)
            """, ("deployment", scope.DeploymentId), ("document", document.VersionId),
            ("digest", DefinitionContent.Digest(DefinitionContent.Encode(document))),
            ("json", DefinitionContent.Encode(document)));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
