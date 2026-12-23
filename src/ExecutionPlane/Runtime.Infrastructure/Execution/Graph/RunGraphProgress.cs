using System.Text.Json;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class RunGraphProgress
{
    internal static async Task AdvanceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        CompiledWorkflowPlan plan,
        string startJson,
        StepResult result,
        string? next,
        CancellationToken ct)
    {
        if (ParallelActivation.ForkAt(plan, next) is { } fork)
        {
            var start = JsonSerializer.Deserialize<WorkflowStart>(startJson)!;
            var input = await DynamicStepRows.ResolveInputAsync(connection, transaction, scope, start, fork.InputFrom, ct)
                ?? throw new DynamicExecutionRejectedException("parallel_activation_input_denied");
            await ParallelActivation.WriteAsync(connection, transaction, scope.Project, scope.RunId, fork, scope.StepKey, input, ct);
            next = fork.Next;
        }

        var terminal = next is null;
        var terminalJson = terminal
            ? PublishedCatalog.Encode(new WorkflowExecutionResult(scope.RunId, result.Status, null, result.ErrorCode))
            : "";
        await using var command = Db.Command(connection, transaction, scope, """
            UPDATE execution.runs SET dynamic_next=NULLIF(@next,''),
                status=CASE WHEN @terminal THEN @state ELSE status END,
                result_json=CASE WHEN @terminal THEN @result ELSE result_json END,
                finished_at=CASE WHEN @terminal THEN clock_timestamp() ELSE finished_at END,
                revision=revision+1
            WHERE org=@org AND project=@project AND run_id=@run
            """,
            ("next", next ?? ""),
            ("terminal", terminal),
            ("state", result.Status),
            ("result", terminalJson));
        if (await command.ExecuteNonQueryAsync(ct) != 1)
        {
            throw new DynamicExecutionRejectedException("graph_run_missing");
        }
    }
}
