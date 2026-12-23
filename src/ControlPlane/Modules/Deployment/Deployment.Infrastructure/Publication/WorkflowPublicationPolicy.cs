using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

internal sealed record PublicationModel(
    string Provider,
    Guid VersionId);

internal static class WorkflowPublicationPolicy
{
    internal static async Task<PublicationModel> AuthorizeAsync(
        PublicationSession session,
        CompiledPublication compilation,
        string? requestedProvider,
        Guid? requestedVersion,
        CancellationToken cancellationToken)
    {
        foreach (var pin in compilation.Tasks)
        {
            await WorkflowAuthoringCompiler.ReadTaskAsync(session, pin, cancellationToken);
        }

        var references = compilation.McpTools.Select(tool => tool.Reference).Distinct(StringComparer.Ordinal).ToArray();
        var liveTools = await WorkflowAuthoringCompiler.ReadMcpAsync(session, references, cancellationToken);
        var livePins = liveTools.Select(DefinitionContent.Pin).ToHashSet();
        if (compilation.McpTools.Any(tool => !livePins.Contains(DefinitionContent.Pin(tool))))
        {
            throw new DefinitionException("MCP tool is not permitted in project.");
        }

        var (provider, allowed) = await AuthorizeProjectAsync(
            requestedProvider, compilation.Workflow.Plan, session, cancellationToken);
        var version = requestedVersion ?? provider switch
        {
            "mock" => BuiltInModelCatalog.MockVersionId,
            "openai" => BuiltInModelCatalog.OpenAiVersionId,
            _ => throw new DefinitionException("Explicit model version required.")
        };
        await AuthorizeModelsAsync(session, provider, allowed, compilation.Workflow, version, cancellationToken);
        return new PublicationModel(provider, version);
    }

    private static async Task<(string Provider, Dictionary<string, bool> Allowed)> AuthorizeProjectAsync(
        string? requestedProvider,
        CompiledWorkflowPlan plan,
        PublicationSession session,
        CancellationToken ct)
    {
        await using var settings = session.Command("""
            SELECT default_provider,allow_mock,allow_openai,allow_mutations,max_run_budget_usd,allow_anthropic,allow_local
            FROM execution.project_settings WHERE org=@org AND project=@project
            """);
        await using var row = await settings.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct))
        {
            throw new DefinitionException("Project settings missing.");
        }

        var provider = requestedProvider ?? row.GetString(0);
        var allowed = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["mock"] = row.GetBoolean(1),
            ["openai"] = row.GetBoolean(2),
            ["anthropic"] = row.GetBoolean(5),
            ["local"] = row.GetBoolean(6)
        };
        if (!allowed[provider] || !row.GetBoolean(3) && plan.Nodes.Any(node => node.MutationApproval is not null) ||
            plan.MaxCostUsd > row.GetDecimal(4))
        {
            throw new DefinitionException("Project execution policy rejects this workflow.");
        }

        return (provider, allowed);
    }

    private static async Task AuthorizeModelsAsync(
        PublicationSession session,
        string provider,
        IReadOnlyDictionary<string, bool> allowed,
        PreparedWorkflowPlan workflow,
        Guid version,
        CancellationToken ct)
    {
        var agentModels = workflow.Plan.Nodes
            .Where(node => node.Type == "agent")
            .Select(node => workflow.Capabilities.Single(capability =>
                DefinitionContent.Pin(capability).Id == node.CapabilityVersionId))
            .Select(capability => capability.ModelVersionId)
            .Where(model => model.HasValue)
            .Select(model => model!.Value)
            .Distinct()
            .ToArray();
        foreach (var id in agentModels.Append(version).Distinct().Order())
        {
            await ModelRegistry.LockAsync(session.Connection, session.Transaction, id, exclusive: false, ct);
        }

        foreach (var id in agentModels)
        {
            var agentRoute = await ModelRegistry.ReadAsync(
                session.Connection, session.Transaction, session.Scope, id, ct);
            if (agentRoute is not { } exact || !allowed.GetValueOrDefault(exact.Model.Provider))
            {
                throw new DefinitionException("Agent model is not entitled or allowed.");
            }
        }

        var registered = await ModelRegistry.ReadAsync(
            session.Connection, session.Transaction, session.Scope, version, ct);
        if (registered is not { } entry || entry.Model.Provider != provider)
        {
            throw new DefinitionException("Model version is not entitled for this provider.");
        }
    }

}
