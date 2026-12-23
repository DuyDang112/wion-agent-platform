using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

internal sealed record CompiledPublication(
    PreparedWorkflowPlan Workflow,
    DefinitionDraftSnapshot[] Agents,
    TaskVersionPin[] Tasks,
    CapabilityDefinition[] McpTools);

internal sealed class WorkflowAuthoringCompiler(
    IDefinitionCatalog catalog,
    IDefinitionSnapshotReader drafts)
{
    internal async Task<Result<DefinitionDraftSnapshot[]>> ReadAgentsAsync(
        AuthoringRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            ValidateBundle(request);
        }
        catch (DefinitionException exception)
        {
            return Result<DefinitionDraftSnapshot[]>.Failure(PublicationErrors.Rejected(exception));
        }

        var agents = new List<DefinitionDraftSnapshot>();
        foreach (var pin in request.AgentDrafts.OrderBy(pin => pin.Id))
        {
            var draft = await drafts.ReadAsync(pin.Id, "agent", pin.Revision, cancellationToken);
            if (draft is null)
            {
                return Result<DefinitionDraftSnapshot[]>.Failure(PublicationErrors.Conflict);
            }

            agents.Add(draft);
        }

        return Result<DefinitionDraftSnapshot[]>.Success([.. agents]);
    }

    internal async Task<Result<CompiledPublication>> PrepareAsync(
        PublicationSession session,
        AuthoringRequest request,
        Result<DefinitionDraftSnapshot[]> agents,
        CancellationToken cancellationToken)
    {
        if (!agents.IsSuccess)
        {
            return Result<CompiledPublication>.Failure(agents.Error!);
        }

        try
        {
            return Result<CompiledPublication>.Success(await CompileAsync(
                session, request, agents.Value, cancellationToken));
        }
        catch (DefinitionException exception)
        {
            return Result<CompiledPublication>.Failure(PublicationErrors.Rejected(exception));
        }
    }

    private async Task<CompiledPublication> CompileAsync(
        PublicationSession session,
        AuthoringRequest request,
        DefinitionDraftSnapshot[] agents,
        CancellationToken cancellationToken)
    {
        var taskPins = request.TaskVersions ?? [];
        var capabilities = catalog.Capabilities.Concat(request.Agents).ToList();
        foreach (var pin in taskPins.OrderBy(pin => pin.VersionId))
        {
            capabilities.Add(await ReadTaskAsync(session, pin, cancellationToken));
        }

        foreach (var agent in agents)
        {
            capabilities.Add(JsonSerializer.Deserialize<CapabilityDefinition>(agent.Body, DraftJson.Options)!);
        }

        var references = ToolReferences(request.Workflow!.Nodes, capabilities);
        var tools = await ReadMcpAsync(session, references, cancellationToken);
        capabilities.AddRange(tools);
        var workflow = new WorkflowPlanCompiler().Prepare(request.Workflow!, capabilities);
        var requiredTasks = workflow.Plan.Nodes
            .Where(node => node.TaskKind is not (null or TaskKind.Custom or TaskKind.RegisteredTool or TaskKind.Mcp))
            .Select(node => node.CapabilityVersionId!.Value);
        if (!taskPins.Select(pin => pin.VersionId).ToHashSet().SetEquals(requiredTasks))
        {
            throw new DefinitionException("Workflow must pin precisely the declarative tasks it references.");
        }

        var usedVersions = workflow.Plan.Nodes
            .SelectMany(node => new[] { node.CapabilityVersionId, node.FunctionVersionId })
            .ToHashSet();
        var usedTools = tools.Where(tool => usedVersions.Contains(DefinitionContent.Pin(tool).Id)).ToArray();
        return new CompiledPublication(workflow, agents, taskPins, usedTools);
    }

    internal static async Task<CapabilityDefinition> ReadTaskAsync(
        PublicationSession session,
        TaskVersionPin pin,
        CancellationToken cancellationToken) =>
        await DeclarativeTaskStore.ReadGrantedVersionAsync(
            session.Connection, session.Transaction, session.Scope, pin.VersionId, pin.Digest, cancellationToken)
            ?? throw new DefinitionException("Pinned task version is unavailable.");

    internal static Task<CapabilityDefinition[]> ReadMcpAsync(
        PublicationSession session,
        string[] references,
        CancellationToken cancellationToken) => McpRegistry.ReadCapabilitiesAsync(
            session.Connection, session.Transaction, session.Scope, references, cancellationToken);

    private static string[] ToolReferences(
        NodeDefinition[] nodes,
        List<CapabilityDefinition> capabilities)
    {
        var agents = nodes.Where(node => node?.Type == "agent")
            .Select(node => node.Uses)
            .ToHashSet(StringComparer.Ordinal);
        return nodes.Where(node => node?.Type == "task")
            .Select(node => node.Uses)
            .Concat(capabilities.Where(capability => agents.Contains(capability.Reference))
                .Select(capability => capability.AgentProfile?.ReadOnlyFunction))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static void ValidateBundle(AuthoringRequest request)
    {
        if (request.Workflow?.Nodes is not { Length: >= 1 and <= 32 } ||
            request.Provider is not (null or "mock" or "openai" or "anthropic" or "local") ||
            request.Agents is not { Length: <= 8 } || request.AgentDrafts is not { Length: <= 8 } ||
            request.Agents.Length + request.AgentDrafts.Length > 8 ||
            request.Agents.Any(agent => agent is null || agent.Kind != "agent" || agent.HandlerKey is not null) ||
            request.AgentDrafts.Any(pin => pin is null || pin.Id == Guid.Empty || pin.Revision < 1) ||
            request.AgentDrafts.Select(pin => pin.Id).Distinct().Count() != request.AgentDrafts.Length)
        {
            throw new DefinitionException("Invalid authoring bundle.");
        }

        var tasks = request.TaskVersions ?? [];
        if (tasks.Length > 32 || tasks.Any(pin => pin is null || pin.VersionId == Guid.Empty ||
            !DefinitionRules.ValidDigest(pin.Digest)) ||
            tasks.Select(pin => pin.VersionId).Distinct().Count() != tasks.Length)
        {
            throw new DefinitionException("Invalid task version pins.");
        }
    }
}
