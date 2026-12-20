using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>End node is verified from the live cursor and durable predecessor receipt, not caller output.</summary>
public sealed class DynamicRunFinalizer(
    NpgsqlDataSource db, ArtifactCrypto crypto, PublishedCatalog catalog, RunActivityAuthorizer auth)
{
    public async Task<Result<WorkflowExecutionResult>> FinishAsync(DynamicNodeRequest request,
        ExecutionScope scope, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.StartJson != PublishedCatalog.Encode(request.Start) ||
            !await auth.CheckDbAsync(c, tx, scope, ct, finalizer: true)) return Denied();
        var pin = await catalog.ReadAsync(c, tx, scope.Project, scope.DeploymentId, ct);
        var node = pin.IsSuccess && pin.Value.Digest == current.Digest
            ? DynamicExecution.Node(pin.Value.Manifest.Plan, scope.StepKey) : null;
        if (node is not { Type: "end" } || request.NodeId != scope.StepKey) return Denied();

        if (current.State == "completed" && current.Result is not null)
        {
            var existing = await DynamicStepRows.ReadAsync(c, tx, scope, node.Id, ct);
            return existing?.State == "completed"
                ? Result<WorkflowExecutionResult>.Success(JsonSerializer.Deserialize<WorkflowExecutionResult>(current.Result)!)
                : Denied();
        }
        if (current.State is not ("accepted" or "running") || current.Cursor != node.Id ||
            !await RunActivityAuthorizer.IsEnabledAsync(c, tx, scope, ct)) return Denied();

        var output = await DynamicStepRows.ResolveInputAsync(c, tx, scope, request.Start, node.InputFrom, ct);
        if (output is null) return Denied();
        var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, output.ArtifactId, ct);
        if (stored is null || stored.Value.Reference != output) return Denied();
        var plan = pin.Value.Manifest.Plan!;
        if (!await AgentKnowledgeAccess.AllowsContextAsync(c, tx, scope, plan, node, ct)) return Denied();
        var conversation = plan.Nodes.Any(n => n.ConversationMemory && n.Id == node.InputFrom);
        if (conversation && !(await ConversationMemory.ReadAsync(crypto, c, tx, scope, ct)).IsSuccess)
            return Denied();
        var result = new WorkflowExecutionResult(scope.RunId, "completed", output, null) { Outcome = node.Outcome };
        var step = new StepResult("completed", output, null, null);
        await using (var cmd = Db.Command(c, tx, scope, """
            INSERT INTO execution.step_executions(org,project,run_id,node_id,invocation_id,attempt,input_ref,state,result_json,finished_at)
            VALUES(@org,@project,@run,@node,@invocation,@attempt,@input,'completed',@step,clock_timestamp())
            """, ("node", node.Id), ("invocation", scope.InvocationId), ("attempt", scope.AttemptNo),
            ("input", PublishedCatalog.Encode(output)), ("step", PublishedCatalog.Encode(step))))
            await cmd.ExecuteNonQueryAsync(ct);
        await using (var cmd = Db.Command(c, tx, scope, """
            UPDATE execution.runs SET status='completed',dynamic_next=NULL,
                result_json=@result,finished_at=clock_timestamp(),revision=revision+1
            WHERE org=@org AND project=@project AND run_id=@run
            """, ("result", PublishedCatalog.Encode(result))))
            await cmd.ExecuteNonQueryAsync(ct);
        if (conversation)
            await ConversationMemory.AdvanceAsync(c, tx, scope, output, ct);
        await tx.CommitAsync(ct);
        return Result<WorkflowExecutionResult>.Success(result);
    }

    private static Result<WorkflowExecutionResult> Denied() =>
        RuntimeErrors.Fail<WorkflowExecutionResult>("dynamic_finish_denied", ErrorKind.Forbidden);
}
