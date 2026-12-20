using WionAgent.BuildingBlocks.Domain;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class ControlStepWriter
{
    internal static async Task OpenAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope scope,
        ArtifactReference input, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            INSERT INTO execution.step_executions(org,project,run_id,node_id,invocation_id,attempt,input_ref,state)
            VALUES(@org,@project,@run,@node,@invocation,@attempt,@input,'running')
            ON CONFLICT(org,project,run_id,node_id) DO UPDATE SET attempt=EXCLUDED.attempt
            WHERE step_executions.state='running' AND step_executions.invocation_id=EXCLUDED.invocation_id
                AND step_executions.input_ref=EXCLUDED.input_ref AND step_executions.attempt<=EXCLUDED.attempt
            """, ("node", scope.StepKey), ("invocation", scope.InvocationId), ("attempt", scope.AttemptNo),
            ("input", PublishedCatalog.Encode(input)));
        if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            throw new DynamicExecutionRejectedException("control_receipt_denied");
    }

    internal static async Task CompleteAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope scope,
        StepResult result, string? next, CancellationToken ct)
    {
        await using (var cmd = Db.Command(c, tx, scope, """
            UPDATE execution.step_executions SET state=@state,result_json=@result,finished_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node AND attempt=@attempt
              AND state='running'
            """, ("state", result.Status), ("result", PublishedCatalog.Encode(result)),
            ("node",scope.StepKey), ("attempt",scope.AttemptNo)))
            if (await cmd.ExecuteNonQueryAsync(ct) != 1)
                throw new DynamicExecutionRejectedException("control_receipt_conflict");

        bool terminal = next is null;
        var runResult = terminal ? PublishedCatalog.Encode(new WorkflowExecutionResult(scope.RunId,
            result.Status, null, result.ErrorCode)) : "";
        await using var update = Db.Command(c, tx, scope, """
            UPDATE execution.runs SET dynamic_next=NULLIF(@next,''),
                status=CASE WHEN @terminal THEN @status ELSE status END,
                result_json=CASE WHEN @terminal THEN @result ELSE result_json END,
                finished_at=CASE WHEN @terminal THEN clock_timestamp() ELSE finished_at END,
                revision=revision+1
            WHERE org=@org AND project=@project AND run_id=@run
            """, ("next",next ?? ""),("terminal",terminal),("status",result.Status),("result",runResult));
        if (await update.ExecuteNonQueryAsync(ct) != 1)
            throw new DynamicExecutionRejectedException("control_run_missing");
    }
}
