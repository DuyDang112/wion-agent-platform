using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Core;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class StepOutputVerifier
{
    internal static async Task<Result<ArtifactReference>> StorePureAsync(
        ArtifactCrypto crypto,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        StepResult result,
        CapabilityDefinition capability,
        string json,
        CancellationToken ct)
    {
        if (result.Output is not { } output || output.ArtifactId != ExecutionIdentity.StepOutput(scope) ||
            result.Route is not null || !BoundedObjectSchema.Validate(json, capability.OutputSchema))
        {
            return RuntimeErrors.Fail<ArtifactReference>("task_output_invalid");
        }

        return await PostgresJsonArtifacts.PutAsync(
            crypto,
            connection,
            transaction,
            scope.Project,
            scope.RunId,
            output,
            "tool_output",
            json,
            ct);
    }

    internal static async Task<string?> VerifyAsync(
        ArtifactCrypto crypto,
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        CompiledWorkflowPlan plan,
        CompiledNode node,
        ArtifactReference input,
        StepResult result,
        CapabilityDefinition? preparedCapability,
        CancellationToken ct)
    {
        if (node.Type == "switch")
        {
            var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, input.ArtifactId, ct);
            if (stored is null || stored.Value.Reference != input || result.Output is not null)
            {
                return null;
            }

            var selected = ConditionEvaluator.Select(node, stored.Value.Json);
            return selected == result.Route ? selected : null;
        }

        var finalSlot = node.FunctionVersionId is null ? 0 : 1;
        var expected = node.Type == "agent" ? ExecutionIdentity.ModelOutput(scope, finalSlot) : ExecutionIdentity.StepOutput(scope);
        if (result.Output is not { } output || output.ArtifactId != expected || result.Route is not null)
        {
            return null;
        }

        var persisted = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, expected, ct);
        var cap = preparedCapability ?? await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct);
        if (persisted is null || cap is null || persisted.Value.Reference != output ||
            !BoundedObjectSchema.Validate(persisted.Value.Json, cap.OutputSchema))
        {
            return null;
        }

        var verified = node.Type == "agent"
            ? await VerifyAgentAsync(crypto, c, tx, scope, plan, node, input, persisted.Value, cap, finalSlot, ct)
            : persisted.Value.Kind == "tool_output" &&
                (!node.InvokesTool || await VerifyToolReceiptAsync(c, tx, scope, node, input, output, cap, ct));
        return verified ? node.Next : null;
    }

    private static async Task<bool> VerifyAgentAsync(
        ArtifactCrypto crypto,
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        CompiledWorkflowPlan plan,
        CompiledNode node,
        ArtifactReference input,
        PostgresJsonArtifacts.ArtifactRow output,
        CapabilityDefinition capability,
        int finalSlot,
        CancellationToken ct)
    {
        var receipt = await PostgresModelCallStore.ReadRowAsync(c, tx, scope, ExecutionIdentity.Call(scope, finalSlot), ct);
        if (output.Kind != "candidate" || receipt?.Receipt.State != ModelCallState.Succeeded ||
            receipt.Receipt.Result?.Output != output.Reference ||
            !AgentContentPolicy.ValidateOutput(capability.AgentProfile, output.Json).IsSuccess)
        {
            return false;
        }

        if (capability.AgentProfile is not null &&
            !await AgentKnowledgeAccess.AllowsContextAsync(c, tx, scope, plan, node, ct))
        {
            return false;
        }

        if (node.ConversationMemory &&
            !(await ConversationMemory.ReadAsync(crypto, c, tx, scope, ct)).IsSuccess)
        {
            return false;
        }

        if (finalSlot == 0)
        {
            return true;
        }

        var function = await ToolCallStore.ReadAsync(c, tx, scope, ct);
        return function is { State: "confirmed", Mutation: false } &&
            function.Capability == node.FunctionVersionId && function.Invocation == scope.InvocationId &&
            function.InputDigest == input.Sha256 && await AgentFunctionReceipt.HasIntentAsync(crypto, c, tx, scope, ct);
    }

    private static async Task<bool> VerifyToolReceiptAsync(
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        CompiledNode node,
        ArtifactReference input,
        ArtifactReference output,
        CapabilityDefinition capability,
        CancellationToken ct)
    {
        var receipt = await ToolCallStore.ReadAsync(c, tx, scope, ct);
        return receipt is { State: "confirmed" } && receipt.Output == output &&
            receipt.Invocation == scope.InvocationId && receipt.Capability == node.CapabilityVersionId &&
            receipt.InputDigest == input.Sha256 && receipt.Handler == capability.HandlerKey &&
            (capability.TaskSpec?.Http is null || receipt.RequestFingerprint is not null);
    }
}
