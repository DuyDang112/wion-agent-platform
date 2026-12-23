using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

public sealed class PinnedAgentExecutionReader : IPinnedAgentExecutionReader
{
    private readonly NpgsqlDataSource _db;
    private readonly IBoundPublishedExecutionReader _published;

    public PinnedAgentExecutionReader(
        NpgsqlDataSource db,
        PublishedCatalog catalog,
        RunActivityAuthorizer authorizer) : this(db, new BoundPublishedExecutionReader(catalog, authorizer))
    {
    }

    internal PinnedAgentExecutionReader(
        NpgsqlDataSource db,
        IBoundPublishedExecutionReader published)
    {
        _db = db;
        _published = published;
    }

    public async Task<Result<PinnedAgentExecution>> GetAsync(
        ExecutionScope scope,
        CancellationToken ct)
    {
        if (!DynamicExecution.IsScope(scope))
        {
            return RuntimeErrors.Fail<PinnedAgentExecution>("agent_pin_denied", ErrorKind.Forbidden);
        }

        await using var connection = await Db.OpenAsync(_db, scope.Project, ct);
        var pin = await _published.ReadForRunAsync(connection, scope, ct);
        if (!pin.IsSuccess)
        {
            return pin.Error!.Code == IBoundPublishedExecutionReader.AuthorityDenied
                ? RuntimeErrors.Fail<PinnedAgentExecution>("agent_pin_denied", ErrorKind.Forbidden)
                : Result<PinnedAgentExecution>.Failure(pin.Error);
        }

        var publishedAgent = pin.Value.ForStep(scope.StepKey);
        if (publishedAgent.Manifest.Plan is not { } plan)
        {
            return RuntimeErrors.Fail<PinnedAgentExecution>("agent_pin_denied", ErrorKind.Forbidden);
        }

        return await ReadAgentAsync(connection, scope, publishedAgent, plan, ct);
    }

    private static async Task<Result<PinnedAgentExecution>> ReadAgentAsync(
        NpgsqlConnection connection,
        ExecutionScope scope,
        PublishedExecutionSnapshot publishedAgent,
        CompiledWorkflowPlan plan,
        CancellationToken ct)
    {
        var node = DynamicExecution.Node(plan, scope.StepKey);
        if (node is not { Type: "agent" })
        {
            return RuntimeErrors.Fail<PinnedAgentExecution>("agent_node_denied", ErrorKind.Forbidden);
        }

        var capability = await CapabilityReader.ReadAsync(connection, null, scope.Project, node, ct);
        var input = await DynamicStepRows.GetPreparedInputAsync(connection, null, scope, ct);
        if (capability is null || input is null || node.CapabilityVersionId is not { } agentId ||
            capability.ModelVersionId is { } explicitModel && explicitModel != publishedAgent.Manifest.ModelVersionId)
        {
            return RuntimeErrors.Fail<PinnedAgentExecution>("agent_node_unprepared", ErrorKind.Forbidden);
        }

        if (!await AgentKnowledgeAccess.AllowsContextAsync(connection, null, scope, plan, node, ct))
        {
            return RuntimeErrors.Fail<PinnedAgentExecution>("agent_knowledge_access_denied", ErrorKind.Forbidden);
        }

        var function = await CapabilityReader.ReadFunctionAsync(connection, null, scope.Project, node, ct);
        if (node.FunctionVersionId.HasValue &&
            (function is null || !function.ReadOnly || function.Reference != capability.AgentProfile?.ReadOnlyFunction ||
                function.HandlerKey is not ("orders.http-lookup.v1" or "orders.mcp-lookup.v1") &&
                !McpToolBinding.IsHandler(function.HandlerKey)))
        {
            return RuntimeErrors.Fail<PinnedAgentExecution>("agent_function_pin_denied", ErrorKind.Forbidden);
        }

        return Result<PinnedAgentExecution>.Success(new(
            new(
                agentId,
                publishedAgent.Manifest.ModelVersionId,
                publishedAgent.Digest,
                publishedAgent.Model.Provider,
                publishedAgent.Model.Model,
                publishedAgent.Model.MaxOutputTokens)
            {
                PriceVersionId = publishedAgent.Manifest.PriceVersionId,
                PolicyVersionId = publishedAgent.Manifest.PolicyVersionId
            },
            new(capability.InputSchema, capability.OutputSchema)
            {
                Instruction = capability.Instruction
            },
            input)
        {
            Profile = capability.AgentProfile,
            Function = function is null
                ? null
                : new(node.FunctionVersionId!.Value, function.HandlerKey!, function.InputSchema, function.OutputSchema)
        });
    }
}
