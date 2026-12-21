using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Privileged publishing boundary. Runtime credentials cannot publish or mutate versions.</summary>
public sealed class DefinitionPublisher(NpgsqlDataSource admin)
{
    public async Task<Guid> PublishAsync(ProjectScope scope, WorkflowDefinition definition,
        IReadOnlyList<CapabilityDefinition> capabilities, string provider, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(admin, scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var id = await PublishInTransactionAsync(c, tx, scope, definition, capabilities, provider, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public static Task PublishCapabilityInTransactionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectScope scope, CapabilityDefinition capability, CancellationToken ct) =>
        PublishVersionAsync(connection, transaction, scope, "capability", capability.Name, capability.Version,
            DefinitionContent.Pin(capability).Id, DefinitionContent.Encode(capability), ct);

    /// <summary>Publish and atomically commit caller-owned control-plane metadata in the same transaction.
    /// Caller must use a trusted, scoped publisher connection and roll back on any failure.</summary>
    public async Task<Guid> PublishInTransactionAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, WorkflowDefinition definition, IReadOnlyList<CapabilityDefinition> capabilities,
        string provider, CancellationToken ct, Guid? modelVersionId = null)
    {
        var plan = new WorkflowCompiler().Compile(definition, capabilities);
        if (plan.CompilerVersion == WorkflowCompiler.TaskVersion)
        {
            if (!DeclarativeTaskStore.PublicationEnabled ||
                plan.Nodes.Any(node => node.TaskKind is not (null or TaskKind.Http or TaskKind.Mcp)))
                throw new DefinitionException("Task workflow publication is disabled for this plan.");
            await DeclarativeTaskStore.LockProjectAsync(c, tx, scope, false, ct);
        }
        var profile = provider switch
        {
            "mock" => DefaultExecutionProfile.Deployment,
            "openai" => DefaultExecutionProfile.RealDeployment,
            "anthropic" or "local" => DefaultExecutionProfile.Deployment,
            _ => throw new DefinitionException("Unsupported provider profile.")
        };
        var catalog = new PublishedCatalog(admin, new PublishedSnapshotCache());
        var basePin = await catalog.ReadAsync(c, tx, scope, profile, ct);
        if (!basePin.IsSuccess) throw new DefinitionException("Bootstrap required.");

        var selected = basePin.Value.Manifest;
        var version = modelVersionId ?? selected.ModelVersionId;
        var usedAgents = plan.Nodes.Where(n => n.Type == "agent").Select(n =>
            (Node: n, Capability: capabilities.Single(x => DefinitionContent.Pin(x).Id == n.CapabilityVersionId))).ToArray();
        foreach (var modelId in usedAgents.Select(x => x.Capability.ModelVersionId ?? version).Append(version).Distinct().Order())
            await ModelRegistry.LockAsync(c, tx, modelId, exclusive: false, ct);
        var registered = await ModelRegistry.ReadAsync(c, tx, scope, version, ct);
        if (registered is not { } route || route.Model.Provider != provider)
            throw new DefinitionException("Model version is not entitled for this provider.");
        if (version != selected.ModelVersionId)
        {
            selected = selected with
            {
                ModelVersionId = version,
                ModelDigest = PublishedCatalog.Digest(PublishedCatalog.Encode(route.Model)),
                PriceVersionId = route.Price.PriceVersionId,
                PriceDigest = PublishedCatalog.Digest(PublishedCatalog.Encode(route.Price))
            };
        }

        List<AgentModelPin> agentModels = [];
        foreach (var (node, capability) in usedAgents)
        {
            if (capability.ModelVersionId is not { } explicitId) continue;
            var agentRoute = await ModelRegistry.ReadAsync(c, tx, scope, explicitId, ct);
            if (agentRoute is not { } exact) throw new DefinitionException("Agent model is not entitled.");
            agentModels.Add(new(node.Id, explicitId, PublishedCatalog.Digest(PublishedCatalog.Encode(exact.Model)),
                exact.Price.PriceVersionId, PublishedCatalog.Digest(PublishedCatalog.Encode(exact.Price))));
        }

        var used = plan.Nodes.Where(n => n.IsExecutable).Select(n => n.CapabilityVersionId!.Value)
            .Concat(plan.Nodes.Where(n => n.FunctionVersionId.HasValue).Select(n => n.FunctionVersionId!.Value))
            .Distinct().ToHashSet();
        var pinnedCapabilities = capabilities.Where(x => used.Contains(DefinitionContent.Pin(x).Id)).ToArray();
        foreach (var capability in pinnedCapabilities)
        {
            var versionId = DefinitionContent.Pin(capability).Id;
            if (McpRegistry.IsHandler(capability.HandlerKey) &&
                !await McpRegistry.AllowsAsync(c, tx, scope, versionId, capability.HandlerKey!, ct))
                throw new DefinitionException("MCP tool is not permitted in project.");
            await PublishVersionAsync(c, tx, scope, "capability", capability.Name, capability.Version,
                versionId, DefinitionContent.Encode(capability), ct);
        }
        if (!await DeclarativeTaskStore.AllowsWorkflowAsync(c, tx, scope, plan, ct))
            throw new DefinitionException("A pinned task is not permitted.");

        await PublishVersionAsync(c, tx, scope, "workflow", plan.Name, plan.Version,
            plan.WorkflowVersionId, DefinitionContent.Encode(plan), ct);
        var id = ExecutionIdentity.Derive(plan.WorkflowVersionId, selected.ModelVersionId == basePin.Value.Manifest.ModelVersionId
            ? $"deployment:{profile:N}" : $"deployment:{profile:N}:{selected.ModelVersionId:N}");
        var manifest = selected with
        {
            DeploymentId = id,
            WorkflowType = DynamicExecution.WorkflowType,
            Plan = plan,
            AgentModels = agentModels.Count == 0 ? null : agentModels.OrderBy(x => x.StepKey, StringComparer.Ordinal).ToArray(),
            SideEffectsDisabled = !plan.Nodes.Any(n => n.MutationApproval is not null)
        };
        string raw = PublishedCatalog.Encode(manifest);
        string digest = PublishedCatalog.Digest(raw);
        await ExecuteAsync(c, tx, scope, """
            INSERT INTO execution.deployments(org,project,deployment_id,digest,canonical_json)
            VALUES(@org,@project,@id,@digest,@json) ON CONFLICT DO NOTHING
            """, ct, ("id", id), ("digest", digest), ("json", raw));
        await RequireAsync(c, tx, scope, """
            SELECT EXISTS(SELECT 1 FROM execution.deployments WHERE org=@org AND project=@project
                AND deployment_id=@id AND digest=@digest AND canonical_json=@json)
            """, ct, ("id", id), ("digest", digest), ("json", raw));
        await ExecuteAsync(c, tx, scope, """
            INSERT INTO execution.deployment_access(org,project,deployment_id)
            VALUES(@org,@project,@id) ON CONFLICT DO NOTHING
            """, ct, ("id", id));
        // Republish cannot re-enable a revoked document. New document content requires a new capability version.
        foreach (var document in pinnedCapabilities.SelectMany(x => x.AgentProfile?.Knowledge ?? []).DistinctBy(x => x.VersionId))
        {
            var documentRaw = DefinitionContent.Encode(document);
            var documentDigest = DefinitionContent.Digest(documentRaw);
            await PublishVersionAsync(c, tx, scope, "knowledge", document.Id, document.Version,
                document.VersionId, documentRaw, ct);
            await ExecuteAsync(c, tx, scope, """
                INSERT INTO execution.knowledge_access(org,project,deployment_id,document_version,digest)
                VALUES(@org,@project,@deployment,@document,@digest) ON CONFLICT DO NOTHING
                """, ct, ("deployment", id), ("document", document.VersionId), ("digest", documentDigest));
        }
        return id;
    }

    private static async Task PublishVersionAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, string kind, string name, int version, Guid id, string raw, CancellationToken ct)
    {
        string digest = DefinitionContent.Digest(raw);
        await ExecuteAsync(c, tx, scope, """
            INSERT INTO execution.published_versions(org,project,version_id,kind,digest,canonical_json)
            VALUES(@org,@project,@id,@kind,@digest,@json) ON CONFLICT DO NOTHING
            """, ct, ("id", id), ("kind", kind), ("digest", digest), ("json", raw));
        await RequireAsync(c, tx, scope, """
            SELECT EXISTS(SELECT 1 FROM execution.published_versions WHERE org=@org AND project=@project
                AND version_id=@id AND kind=@kind AND digest=@digest AND canonical_json=@json)
            """, ct, ("id", id), ("kind", kind), ("digest", digest), ("json", raw));
        await ExecuteAsync(c, tx, scope, """
            INSERT INTO execution.definition_keys(org,project,kind,name,version,version_id,digest)
            VALUES(@org,@project,@kind,@name,@version,@id,@digest) ON CONFLICT DO NOTHING
            """, ct, ("id", id), ("kind", kind), ("name", name), ("version", version), ("digest", digest));
        await RequireAsync(c, tx, scope, """
            SELECT EXISTS(SELECT 1 FROM execution.definition_keys WHERE org=@org AND project=@project
                AND kind=@kind AND name=@name AND version=@version AND version_id=@id AND digest=@digest)
            """, ct, ("id", id), ("kind", kind), ("name", name), ("version", version), ("digest", digest));
    }

    private static async Task ExecuteAsync(NpgsqlConnection c, NpgsqlTransaction tx, ProjectScope scope,
        string sql, CancellationToken ct, params (string, object)[] args)
    {
        await using var command = Db.Command(c, tx, scope, Guid.Empty, sql, args);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task RequireAsync(NpgsqlConnection c, NpgsqlTransaction tx, ProjectScope scope,
        string sql, CancellationToken ct, params (string, object)[] args)
    {
        await using var command = Db.Command(c, tx, scope, Guid.Empty, sql, args);
        if ((bool?)await command.ExecuteScalarAsync(ct) != true)
            throw new DefinitionException("Immutable definition/version conflict.");
    }
}
