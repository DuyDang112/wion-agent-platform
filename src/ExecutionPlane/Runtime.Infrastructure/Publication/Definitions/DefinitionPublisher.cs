using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Privileged publishing boundary for scoped, immutable workflow deployments.</summary>
public sealed class DefinitionPublisher(NpgsqlDataSource admin)
{
    public async Task<Guid> PublishAsync(
        ProjectScope scope,
        WorkflowDefinition definition,
        IReadOnlyList<CapabilityDefinition> capabilities,
        string provider,
        CancellationToken ct)
    {
        await using var connection = await Db.OpenAsync(admin, scope, ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var id = await PublishInTransactionAsync(connection, transaction, scope, definition, capabilities, provider, ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    public static Task PublishCapabilityInTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope scope,
        CapabilityDefinition capability,
        CancellationToken ct) =>
        new PublishedDefinitionWriter(connection, transaction, scope).PublishCapabilityAsync(capability, ct);

    public Task<Guid> PublishInTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope scope,
        WorkflowDefinition definition,
        IReadOnlyList<CapabilityDefinition> capabilities,
        string provider,
        CancellationToken ct,
        Guid? modelVersionId = null) =>
        PublishPreparedAsync(
            connection,
            transaction,
            scope,
            new WorkflowPlanCompiler().Prepare(definition, capabilities),
            provider,
            ct,
            modelVersionId);

    /// <summary>Publishes the compiler result from the caller's scoped transaction.</summary>
    public async Task<Guid> PublishPreparedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope scope,
        PreparedWorkflowPlan prepared,
        string provider,
        CancellationToken ct,
        Guid? modelVersionId = null)
    {
        var plan = prepared.Plan;
        if (!WorkflowPlanValidator.IsValid(plan))
        {
            throw new DefinitionException("Prepared workflow plan is invalid.");
        }

        var capabilities = RequireCapabilityPins(prepared);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, scope, false, ct);
        var profile = ProviderProfile(provider);
        var catalog = new PublishedCatalog(admin, new PublishedSnapshotCache());
        var basePin = await catalog.ReadAsync(connection, transaction, scope, profile, ct);
        if (!basePin.IsSuccess)
        {
            throw new DefinitionException("Bootstrap required.");
        }

        var baseline = basePin.Value.Manifest;
        var version = modelVersionId ?? baseline.ModelVersionId;
        var (selected, agentModels) = await ReadModelPinsAsync(
            connection, transaction, scope, provider, baseline, version, plan, capabilities, ct);

        var writer = new PublishedDefinitionWriter(connection, transaction, scope);
        await PublishCapabilitiesAsync(connection, transaction, scope, writer, capabilities, ct);
        if (!await DeclarativeTaskStore.AllowsWorkflowAsync(connection, transaction, scope, plan, ct))
        {
            throw new DefinitionException("A pinned task is not permitted.");
        }

        await writer.PublishVersionAsync(
            "workflow", plan.Name, plan.Version, plan.WorkflowVersionId, DefinitionContent.Encode(plan), ct);
        var id = ExecutionIdentity.Derive(plan.WorkflowVersionId, version == baseline.ModelVersionId
            ? $"deployment:{profile:N}" : $"deployment:{profile:N}:{version:N}");
        var manifest = selected with
        {
            DeploymentId = id,
            WorkflowType = DynamicExecution.WorkflowType,
            WorkflowQueue = ExecutionTopology.Queue(scope, ExecutionTopology.WorkflowQueue),
            Plan = plan,
            AgentModels = agentModels.Count == 0 ? null : agentModels.OrderBy(pin => pin.StepKey, StringComparer.Ordinal).ToArray(),
            SideEffectsDisabled = !plan.Nodes.Any(node => node.MutationApproval is not null)
        };
        await writer.PublishDeploymentAsync(manifest, ct);

        foreach (var document in capabilities.Values.SelectMany(capability => capability.AgentProfile?.Knowledge ?? [])
                     .DistinctBy(document => document.VersionId))
        {
            await writer.PublishKnowledgeAsync(id, document, ct);
        }

        return id;
    }

    private static Dictionary<Guid, CapabilityDefinition> RequireCapabilityPins(PreparedWorkflowPlan prepared)
    {
        var executable = prepared.Plan.Nodes.Where(node => node.IsExecutable);
        var required = executable
            .Select(node => (Id: node.CapabilityVersionId!.Value, Digest: node.CapabilityDigest!))
            .Concat(executable.Where(node => node.FunctionVersionId.HasValue)
                .Select(node => (node.FunctionVersionId!.Value, node.FunctionDigest!)))
            .ToHashSet();
        var capabilities = new Dictionary<Guid, CapabilityDefinition>();
        foreach (var capability in prepared.Capabilities)
        {
            var pin = DefinitionContent.Pin(capability);
            if (required.Remove(pin))
            {
                capabilities.Add(pin.Id, capability);
            }
        }

        if (required.Count != 0)
        {
            throw new DefinitionException("Prepared workflow capability pin mismatch.");
        }

        return capabilities;
    }

    private static async Task PublishCapabilitiesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope scope,
        PublishedDefinitionWriter writer,
        IReadOnlyDictionary<Guid, CapabilityDefinition> capabilities,
        CancellationToken ct)
    {
        foreach (var (version, capability) in capabilities)
        {
            if (McpRegistry.IsHandler(capability.HandlerKey) &&
                !await McpRegistry.AllowsAsync(connection, transaction, scope, version, capability.HandlerKey!, ct))
            {
                throw new DefinitionException("MCP tool is not permitted in project.");
            }

            await writer.PublishVersionAsync(
                "capability", capability.Name, capability.Version, version, DefinitionContent.Encode(capability), ct);
        }
    }

    private static async Task<(PublishedExecutionManifest Manifest, List<AgentModelPin> AgentModels)> ReadModelPinsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope scope,
        string provider,
        PublishedExecutionManifest baseline,
        Guid version,
        CompiledWorkflowPlan plan,
        IReadOnlyDictionary<Guid, CapabilityDefinition> capabilities,
        CancellationToken ct)
    {
        var agents = plan.Nodes
            .Where(node => node.Type == "agent")
            .Select(node => (node.Id, Model: capabilities[node.CapabilityVersionId!.Value].ModelVersionId))
            .ToArray();
        var modelIds = agents.Select(agent => agent.Model ?? version).Append(version).Distinct().Order();
        foreach (var modelId in modelIds)
        {
            await ModelRegistry.LockAsync(connection, transaction, modelId, exclusive: false, ct);
        }

        var registered = await ModelRegistry.ReadAsync(connection, transaction, scope, version, ct);
        if (registered is not { } route || route.Model.Provider != provider)
        {
            throw new DefinitionException("Model version is not entitled for this provider.");
        }

        var selected = version == baseline.ModelVersionId ? baseline : baseline with
        {
            ModelVersionId = version,
            ModelDigest = PublishedCatalog.Digest(PublishedCatalog.Encode(route.Model)),
            PriceVersionId = route.Price.PriceVersionId,
            PriceDigest = PublishedCatalog.Digest(PublishedCatalog.Encode(route.Price))
        };

        List<AgentModelPin> agentModels = [];
        foreach (var (node, model) in agents.Where(agent => agent.Model.HasValue))
        {
            var explicitId = model!.Value;
            var agentRoute = await ModelRegistry.ReadAsync(connection, transaction, scope, explicitId, ct);
            if (agentRoute is not { } exact)
            {
                throw new DefinitionException("Agent model is not entitled.");
            }

            agentModels.Add(new(
                node,
                explicitId,
                PublishedCatalog.Digest(PublishedCatalog.Encode(exact.Model)),
                exact.Price.PriceVersionId,
                PublishedCatalog.Digest(PublishedCatalog.Encode(exact.Price))));
        }

        return (selected, agentModels);
    }

    private static Guid ProviderProfile(string provider) => provider switch
    {
        "mock" or "anthropic" or "local" => BootstrapProviderProfiles.MockDeploymentId,
        "openai" => BootstrapProviderProfiles.OpenAiDeploymentId,
        _ => throw new DefinitionException("Unsupported provider profile.")
    };
}
