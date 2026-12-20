using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using Npgsql;
using WionAgent.Workflow.Definitions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Infrastructure;

public sealed class PinnedAgentExecutionReader(NpgsqlDataSource db, PublishedCatalog catalog, RunActivityAuthorizer authorizer) : IPinnedAgentExecutionReader
{
    public async Task<Result<PinnedAgentExecution>> GetAsync(ExecutionScope scope, CancellationToken ct)
    {
        if (!DynamicExecution.IsScope(scope))
            return RuntimeErrors.Fail<PinnedAgentExecution>("agent_pin_denied", ErrorKind.Forbidden);
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        if (!await authorizer.CheckDbAsync(c, null, scope, ct)) return RuntimeErrors.Fail<PinnedAgentExecution>("agent_pin_denied", ErrorKind.Forbidden);
        var pin = await catalog.ReadAsync(c, null, scope.Project, scope.DeploymentId, ct);
        if (!pin.IsSuccess) return Result<PinnedAgentExecution>.Failure(pin.Error!);
        var m = pin.Value.ForStep(scope.StepKey);
        await using (var check = Db.Command(c, null, scope, "SELECT manifest_digest FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run"))
            if ((string?)await check.ExecuteScalarAsync(ct) != m.Digest) return RuntimeErrors.Fail<PinnedAgentExecution>("agent_pin_denied", ErrorKind.Forbidden);
        if (m.Manifest.Plan is { } plan)
        {
            var node = DynamicExecution.Node(plan, scope.StepKey);
            if (node is not { Type: "agent" }) return RuntimeErrors.Fail<PinnedAgentExecution>("agent_node_denied", ErrorKind.Forbidden);
            var capability = await CapabilityReader.ReadAsync(c, null, scope.Project, node, ct);
            var input = await DynamicStepRows.GetPreparedInputAsync(c, null, scope, ct);
            if (capability is null || capability.ModelVersionId is { } explicitModel && explicitModel != m.Manifest.ModelVersionId || input is null || node.CapabilityVersionId is not { } agentId)
                return RuntimeErrors.Fail<PinnedAgentExecution>("agent_node_unprepared", ErrorKind.Forbidden);
            if (!await AgentKnowledgeAccess.AllowsContextAsync(c, null, scope, plan, node, ct))
                return RuntimeErrors.Fail<PinnedAgentExecution>("agent_knowledge_access_denied", ErrorKind.Forbidden);
            var function = await CapabilityReader.ReadFunctionAsync(c, null, scope.Project, node, ct);
            if (node.FunctionVersionId.HasValue &&
                (function is null || !function.ReadOnly || function.Reference != capability.AgentProfile?.ReadOnlyFunction ||
                    (function.HandlerKey is not ("orders.http-lookup.v1" or "orders.mcp-lookup.v1") && !McpToolBinding.IsHandler(function.HandlerKey))))
                return RuntimeErrors.Fail<PinnedAgentExecution>("agent_function_pin_denied", ErrorKind.Forbidden);
            return Result<PinnedAgentExecution>.Success(new(
                new(agentId, m.Manifest.ModelVersionId, m.Digest, m.Model.Provider, m.Model.Model, m.Model.MaxOutputTokens)
                { PriceVersionId = m.Manifest.PriceVersionId, PolicyVersionId = m.Manifest.PolicyVersionId },
                new(capability.InputSchema, capability.OutputSchema) { Instruction = capability.Instruction }, input)
                {
                    Profile = capability.AgentProfile,
                    Function = function is null ? null : new(node.FunctionVersionId!.Value, function.HandlerKey!,
                        function.InputSchema, function.OutputSchema)
                });
        }
        return RuntimeErrors.Fail<PinnedAgentExecution>("agent_pin_denied", ErrorKind.Forbidden);
    }
}
