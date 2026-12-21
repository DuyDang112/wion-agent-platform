using Npgsql;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Abstractions.Execution;
using System.Text.Json;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

internal sealed record PreparedAuthoring(WorkflowDefinition Workflow, CapabilityDefinition[] Capabilities,
    string Provider, CompiledWorkflowPlan Plan, Guid? ModelVersionId);

internal sealed class AuthoringCompiler(BusinessCatalog catalog, ControlDatabase db)
{
    internal async Task ValidateAgentAsync(CapabilityDefinition agent, CancellationToken ct)
    {
        if (agent is null || agent.Kind != "agent" || agent.HandlerKey is not null)
            throw new DefinitionException("Only declarative agents can be authored.");
        // Compile a synthetic one-agent graph, including its pinned function dependency.
        var probe = new WorkflowDefinition
        {
            Name = "agent-validation",
            Version = 1,
            Entrypoint = "agent",
            InputSchema = agent.InputSchema,
            MaxModelCalls = 2,
            MaxCostUsd = 1,
            Nodes = [new() { Id = "agent", Type = "agent", Uses = agent.Reference, Next = "done", TimeoutSeconds = 40 },
                     new() { Id = "done", Type = "end", InputFrom = "agent", Outcome = "completed" }]
        };
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var registry = await McpRegistry.ReadCapabilitiesAsync(c, tx, db.Scope,
            agent.AgentProfile?.ReadOnlyFunction is { } function ? [function] : [], ct);
        if (agent.ModelVersionId is { } model && await ModelRegistry.ReadAsync(c, tx, db.Scope, model, ct) is null)
            throw new DefinitionException("Agent model is not entitled.");
        _ = new WorkflowCompiler().Compile(probe, [.. catalog.Capabilities, .. registry, agent]);
    }

    internal async Task<PreparedAuthoring> PrepareAsync(AuthoringRequest request, NpgsqlConnection c,
        NpgsqlTransaction tx, CancellationToken ct)
    {
        if (request.Workflow?.Nodes is not { Length: >= 1 and <= 32 } nodes ||
            request.Provider is not (null or "mock" or "openai" or "anthropic" or "local") ||
            request.Agents is not { Length: <= 8 } || request.AgentDrafts is not { Length: <= 8 } ||
            request.Agents.Length + request.AgentDrafts.Length > 8 ||
            request.Agents.Any(a => a is null || a.Kind != "agent" || a.HandlerKey is not null) ||
            request.AgentDrafts.Any(p => p is null || p.Id == Guid.Empty || p.Revision < 1) ||
            request.AgentDrafts.Select(p => p.Id).Distinct().Count() != request.AgentDrafts.Length)
            throw new DefinitionException("Invalid authoring bundle.");
        var capabilities = catalog.Capabilities.Concat(request.Agents).ToList();
        var taskPins = request.TaskVersions ?? [];
        if (taskPins.Length > 32 || taskPins.Any(pin => pin is null || pin.VersionId == Guid.Empty ||
            pin.Digest is not { Length: 64 } || pin.Digest.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f'))) ||
            taskPins.Select(pin => pin.VersionId).Distinct().Count() != taskPins.Length)
            throw new DefinitionException("Invalid task version pins.");
        if (taskPins.Length > 0)
        {
            await DeclarativeTaskStore.LockProjectAsync(c, tx, db.Scope, false, ct);
            foreach (var task in taskPins.OrderBy(pin => pin.VersionId))
                capabilities.Add(await DeclarativeTaskStore.ReadGrantedVersionAsync(c, tx, db.Scope, task.VersionId, task.Digest, ct)
                    ?? throw new DefinitionException("Pinned task version is unavailable."));
        }
        // Lock exact agent draft revisions; stale or archived references cannot silently publish latest.
        foreach (var pin in request.AgentDrafts.OrderBy(p => p.Id))
        {
            await using var cmd = db.Command(c, tx, """
                SELECT body FROM control.drafts WHERE org=@org AND project=@project AND id=@id
                AND kind='agent' AND revision=@revision AND NOT archived FOR SHARE
                """, ("id", pin.Id), ("revision", pin.Revision));
            if (await cmd.ExecuteScalarAsync(ct) is not string raw)
                throw new DraftConflictException();
            capabilities.Add(JsonSerializer.Deserialize<CapabilityDefinition>(raw, DraftJson.Options)!);
        }
        var agents = nodes.Where(node => node?.Type == "agent").Select(node => node.Uses).ToHashSet(StringComparer.Ordinal);
        var toolReferences = nodes.Where(node => node?.Type is "task" or "tool").Select(node => node.Uses)
            .Concat(capabilities.Where(capability => agents.Contains(capability.Reference))
                .Select(capability => capability.AgentProfile?.ReadOnlyFunction))
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        capabilities.AddRange(await McpRegistry.ReadCapabilitiesAsync(c, tx, db.Scope, toolReferences, ct));
        var plan = new WorkflowCompiler().Compile(request.Workflow, capabilities);
        if (!taskPins.Select(pin => pin.VersionId).ToHashSet().SetEquals(plan.Nodes
            .Where(node => node.TaskKind is not (null or TaskKind.Mcp)).Select(node => node.CapabilityVersionId!.Value)))
            throw new DefinitionException("Workflow must pin precisely the declarative tasks it references.");
        await using (var gate = db.Command(c, tx, "SELECT pg_advisory_xact_lock_shared(hashtextextended(@org::text || ':' || @project::text,1810))"))
            await gate.ExecuteNonQueryAsync(ct);
        await using var settings = db.Command(c, tx, """
            SELECT default_provider,allow_mock,allow_openai,allow_mutations,max_run_budget_usd,allow_anthropic,allow_local
            FROM execution.project_settings WHERE org=@org AND project=@project
            """);
        await using var row = await settings.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) throw new DefinitionException("Project settings missing.");
        var provider = request.Provider ?? row.GetString(0);
        var allowed = new Dictionary<string, bool>(StringComparer.Ordinal)
        { ["mock"] = row.GetBoolean(1), ["openai"] = row.GetBoolean(2), ["anthropic"] = row.GetBoolean(5), ["local"] = row.GetBoolean(6) };
        if (!allowed[provider] ||
            (!row.GetBoolean(3) && plan.Nodes.Any(n => n.MutationApproval is not null)) || plan.MaxCostUsd > row.GetDecimal(4))
            throw new DefinitionException("Project execution policy rejects this workflow.");
        await row.DisposeAsync();
        var selectedId = request.ModelVersionId ?? (provider == "mock" ? DefaultExecutionProfile.Model :
            provider == "openai" ? DefaultExecutionProfile.RealModel : throw new DefinitionException("Explicit model version required."));
        var agentModels = plan.Nodes.Where(n => n.Type == "agent").Select(n =>
            capabilities.Single(x => DefinitionContent.Pin(x).Id == n.CapabilityVersionId).ModelVersionId)
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        foreach (var id in agentModels.Append(selectedId).Distinct().Order())
            await ModelRegistry.LockAsync(c, tx, id, exclusive: false, ct);
        foreach (var id in agentModels)
        {
            var agentRoute = await ModelRegistry.ReadAsync(c, tx, db.Scope, id, ct);
            if (agentRoute is not { } exact || !allowed.GetValueOrDefault(exact.Model.Provider))
                throw new DefinitionException("Agent model is not entitled or allowed.");
        }
        var registered = await ModelRegistry.ReadAsync(c, tx, db.Scope, selectedId, ct);
        if (registered is not { } entry || entry.Model.Provider != provider)
            throw new DefinitionException("Model version is not entitled for this provider.");
        return new(request.Workflow, capabilities.ToArray(), provider, plan, selectedId);
    }

    internal static CompilationPreview Preview(CompiledWorkflowPlan p) =>
        new(p.WorkflowVersionId, p.CompilerVersion, p.Nodes.Length, p.MaxModelCalls, p.MaxCostUsd);
}
internal sealed class DraftConflictException : Exception;
