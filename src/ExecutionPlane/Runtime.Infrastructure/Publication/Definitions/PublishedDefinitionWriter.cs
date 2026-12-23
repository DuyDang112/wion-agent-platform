using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Persists exact definition and deployment content within the publisher's locked transaction.</summary>
internal sealed class PublishedDefinitionWriter(NpgsqlConnection connection, NpgsqlTransaction transaction, ProjectScope scope)
{
    internal Task PublishCapabilityAsync(CapabilityDefinition capability, CancellationToken ct)
    {
        var raw = DefinitionContent.Encode(capability);
        return PublishVersionAsync("capability", capability.Name, capability.Version, DefinitionContent.Id(raw), raw, ct);
    }

    internal async Task PublishVersionAsync(string kind, string name, int version, Guid id, string raw, CancellationToken ct)
    {
        var digest = DefinitionContent.Digest(raw);
        await ExecuteAsync("""
            INSERT INTO execution.published_versions(org,project,version_id,kind,digest,canonical_json)
            VALUES(@org,@project,@id,@kind,@digest,@json) ON CONFLICT DO NOTHING
            """, ct, ("id", id), ("kind", kind), ("digest", digest), ("json", raw));
        await RequireAsync("""
            SELECT EXISTS(SELECT 1 FROM execution.published_versions WHERE org=@org AND project=@project
                AND version_id=@id AND kind=@kind AND digest=@digest AND canonical_json=@json)
            """, ct, ("id", id), ("kind", kind), ("digest", digest), ("json", raw));
        await ExecuteAsync("""
            INSERT INTO execution.definition_keys(org,project,kind,name,version,version_id,digest)
            VALUES(@org,@project,@kind,@name,@version,@id,@digest) ON CONFLICT DO NOTHING
            """, ct, ("id", id), ("kind", kind), ("name", name), ("version", version), ("digest", digest));
        await RequireAsync("""
            SELECT EXISTS(SELECT 1 FROM execution.definition_keys WHERE org=@org AND project=@project
                AND kind=@kind AND name=@name AND version=@version AND version_id=@id AND digest=@digest)
            """, ct, ("id", id), ("kind", kind), ("name", name), ("version", version), ("digest", digest));
    }

    internal async Task PublishDeploymentAsync(PublishedExecutionManifest manifest, CancellationToken ct)
    {
        var id = manifest.DeploymentId;
        var raw = PublishedCatalog.Encode(manifest);
        var digest = PublishedCatalog.Digest(raw);
        await ExecuteAsync("""
            INSERT INTO execution.deployments(org,project,deployment_id,digest,canonical_json)
            VALUES(@org,@project,@id,@digest,@json) ON CONFLICT DO NOTHING
            """, ct, ("id", id), ("digest", digest), ("json", raw));
        await RequireAsync("""
            SELECT EXISTS(SELECT 1 FROM execution.deployments WHERE org=@org AND project=@project
                AND deployment_id=@id AND digest=@digest AND canonical_json=@json)
            """, ct, ("id", id), ("digest", digest), ("json", raw));
        await ExecuteAsync("""
            INSERT INTO execution.deployment_access(org,project,deployment_id)
            VALUES(@org,@project,@id) ON CONFLICT DO NOTHING
            """, ct, ("id", id));
    }

    internal async Task PublishKnowledgeAsync(Guid deployment, KnowledgeDocument document, CancellationToken ct)
    {
        var raw = DefinitionContent.Encode(document);
        await PublishVersionAsync("knowledge", document.Id, document.Version, document.VersionId, raw, ct);
        await ExecuteAsync("""
            INSERT INTO execution.knowledge_access(org,project,deployment_id,document_version,digest)
            VALUES(@org,@project,@deployment,@document,@digest) ON CONFLICT DO NOTHING
            """, ct, ("deployment", deployment), ("document", document.VersionId), ("digest", DefinitionContent.Digest(raw)));
    }

    private async Task ExecuteAsync(string sql, CancellationToken ct, params (string, object)[] args)
    {
        await using var command = Db.Command(connection, transaction, scope, Guid.Empty, sql, args);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task RequireAsync(string sql, CancellationToken ct, params (string, object)[] args)
    {
        await using var command = Db.Command(connection, transaction, scope, Guid.Empty, sql, args);
        if ((bool?)await command.ExecuteScalarAsync(ct) != true)
        {
            throw new DefinitionException("Immutable definition/version conflict.");
        }
    }
}
