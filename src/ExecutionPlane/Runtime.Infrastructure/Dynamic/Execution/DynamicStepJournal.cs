using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Commit validated step result and next cursor atomically under the current run lock and lease.</summary>
public sealed class DynamicStepJournal(
    NpgsqlDataSource db, ArtifactCrypto crypto, PublishedCatalog catalog, RunActivityAuthorizer auth)
{
    public async Task<Result<StepResult>> CompleteAsync(ExecutionScope scope, StepResult result, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (result.Status == "completed" && auth.BoundActivityType is
            (DynamicExecution.BusinessActivity or DynamicExecution.ToolActivity))
            await DeclarativeTaskStore.LockProjectAsync(c, tx, scope.Project, false, ct);
        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.State is not ("accepted" or "running") ||
            !await auth.CheckDbAsync(c, tx, scope, ct)) return Denied();

        var row = await DynamicStepRows.ReadAsync(c, tx, scope, scope.StepKey, ct);
        if (row?.Result is { } prior)
            return prior == result ? Result<StepResult>.Success(prior) : Denied();
        if (row is null || row.Attempt != scope.AttemptNo) return Denied();

        var pin = await catalog.ReadAsync(c, tx, scope.Project, scope.DeploymentId, ct);
        var node = pin.IsSuccess && pin.Value.Digest == current.Digest
            ? DynamicExecution.Node(pin.Value.Manifest.Plan, scope.StepKey) : null;
        if (node is null || !node.IsExecutable && node.Type != "switch" ||
            !ParallelReadiness.Allows(pin.Value.Manifest.Plan!, node, current.Cursor)) return Denied();
        bool member = ParallelReadiness.IsMember(pin.Value.Manifest.Plan!, node.Id);
        // Member failure is durable but not terminal until join observes all siblings.
        // This avoids cancelling accounting for a sibling with an in-flight provider claim.

        // A post-claim failure is never evidence that a remote effect did not happen.
        if ((node.Type == "tool" || node.FunctionVersionId is not null) && result.Status == "failed" &&
            await ToolCallStore.ReadAsync(c, tx, scope, ct) is { State: "dispatching" or "unknown" })
            result = new("needs_reconciliation", null, null, "tool_outcome_unknown");

        if (node.Type == "agent" && result.Status == "failed")
        {
            for (var slot = 0; slot <= (node.FunctionVersionId is null ? 0 : 1); slot++)
            {
                var pending = await PostgresModelCallStore.ReadRowAsync(c, tx, scope, ExecutionIdentity.Call(scope, slot), ct);
                if (pending?.Receipt.State is ModelCallState.Dispatching or ModelCallState.UnknownOutcome)
                    result = new("needs_reconciliation", null, null, "model_outcome_unknown");
            }
        }

        if (result.Status == "completed" && node.TaskKind is not null)
        {
            var capability = await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct);
            if (capability is null || node.CapabilityVersionId is not { } version) return Denied();
            var allowed = node.TaskKind == TaskKind.Mcp
                ? await McpRegistry.AllowsAsync(c, tx, scope.Project, version, capability.HandlerKey!, ct)
                : await DeclarativeTaskStore.AllowsAsync(c, tx, scope.Project, version, capability, ct);
            if (!allowed) result = new("failed", null, null, "task_release_denied");
        }

        string? next = null;
        if (result.Status == "completed")
        {
            next = await VerifySuccessAsync(c, tx, scope, pin.Value.Manifest.Plan!, node, row.Input, result, ct);
            if (next is null) return Denied();
        }
        else if (result.Status is not ("failed" or "needs_reconciliation") ||
                 result.Output is not null || result.Route is not null || result.ErrorCode is not { Length: > 0 and <= 128 })
            return Denied();

        await using (var command = Db.Command(c, tx, scope, """
            UPDATE execution.step_executions SET state=@state,result_json=@result,finished_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node AND attempt=@attempt
                AND state='running'
            """, ("state", result.Status), ("result", PublishedCatalog.Encode(result)),
            ("node", scope.StepKey), ("attempt", scope.AttemptNo)))
            if (await command.ExecuteNonQueryAsync(ct) != 1) return Denied();

        if (member) next = current.Cursor;
        var terminal = next is null;
        var terminalJson = terminal ? PublishedCatalog.Encode(new WorkflowExecutionResult(
            scope.RunId, result.Status, null, result.ErrorCode)) : "";
        await using (var command = Db.Command(c, tx, scope, """
            UPDATE execution.runs SET dynamic_next=NULLIF(@next,''),
                status=CASE WHEN @terminal THEN @state ELSE status END,
                result_json=CASE WHEN @terminal THEN @result ELSE result_json END,
                finished_at=CASE WHEN @terminal THEN clock_timestamp() ELSE finished_at END,
                revision=revision+1
            WHERE org=@org AND project=@project AND run_id=@run
            """, ("next", next ?? ""), ("terminal", terminal), ("state", result.Status), ("result", terminalJson)))
            await command.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return Result<StepResult>.Success(result);
    }

    private async Task<string?> VerifySuccessAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ExecutionScope scope, CompiledWorkflowPlan plan, CompiledNode node, ArtifactReference input, StepResult result, CancellationToken ct)
    {
        if (node.Type == "switch")
        {
            var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, input.ArtifactId, ct);
            if (stored is null || stored.Value.Reference != input || result.Output is not null) return null;
            var selected = ConditionEvaluator.Select(node, stored.Value.Json);
            return selected == result.Route ? selected : null;
        }

        var finalSlot = node.FunctionVersionId is null ? 0 : 1;
        var expected = node.Type == "agent" ? ExecutionIdentity.ModelOutput(scope, finalSlot) : ExecutionIdentity.StepOutput(scope);
        if (result.Output is not { } output || output.ArtifactId != expected || result.Route is not null) return null;
        var persisted = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, expected, ct);
        var cap = await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct);
        if (persisted is null || cap is null || persisted.Value.Reference != output ||
            !BoundedObjectSchema.Validate(persisted.Value.Json, cap.OutputSchema)) return null;
        if (node.Type == "agent")
        {
            var receipt = await PostgresModelCallStore.ReadRowAsync(c, tx, scope, ExecutionIdentity.Call(scope, finalSlot), ct);
            if (persisted.Value.Kind != "candidate" || receipt?.Receipt.State != ModelCallState.Succeeded ||
                receipt.Receipt.Result?.Output != output ||
                !AgentContentPolicy.ValidateOutput(cap.AgentProfile, persisted.Value.Json).IsSuccess) return null;
            if (cap.AgentProfile is not null &&
                !await AgentKnowledgeAccess.AllowsContextAsync(c, tx, scope, plan, node, ct)) return null;
            if (node.ConversationMemory &&
                !(await ConversationMemory.ReadAsync(crypto, c, tx, scope, ct)).IsSuccess) return null;
            if (finalSlot == 1)
            {
                var function = await ToolCallStore.ReadAsync(c, tx, scope, ct);
                if (function is not { State: "confirmed", Mutation: false } ||
                    function.Capability != node.FunctionVersionId || function.Invocation != scope.InvocationId ||
                    function.InputDigest != input.Sha256 || !await AgentFunctionReceipt.HasIntentAsync(crypto, c, tx, scope, ct))
                    return null;
            }
        }
        else if (persisted.Value.Kind != "tool_output") return null;
        if (node.Type == "tool" && cap.HandlerKey != "orders.lookup-tool.v1")
        {
            var receipt = await ToolCallStore.ReadAsync(c, tx, scope, ct);
            if (receipt is not { State: "confirmed" } || receipt.Output != output ||
                receipt.Invocation != scope.InvocationId || receipt.Capability != node.CapabilityVersionId ||
                receipt.InputDigest != input.Sha256 || receipt.Handler != cap.HandlerKey ||
                cap.TaskSpec?.Http is not null && receipt.RequestFingerprint is null) return null;
        }
        return node.Next;
    }

    private static Result<StepResult> Denied() =>
        RuntimeErrors.Fail<StepResult>("node_completion_denied", ErrorKind.Forbidden);
}
