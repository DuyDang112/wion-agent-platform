using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal sealed record ParallelJoin(StepResult? Failure, IReadOnlyDictionary<string, ArtifactReference> Outputs)
{
    internal static async Task<ParallelJoin> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        ControlNodeContext context,
        CancellationToken ct)
    {
        var fork = ParallelReadiness.ForkForJoin(context.Plan, context.Node.Id);
        var input = await ParallelActivation.ReadInputAsync(connection, transaction, scope, fork, ct)
            ?? throw new DynamicExecutionRejectedException("join_not_ready");

        var members = fork.Branches!;
        var rows = await DynamicStepRows.ReadBatchAsync(connection, transaction, scope, members, ct);
        var outputs = new Dictionary<string, ArtifactReference>(StringComparer.Ordinal);
        var uncertain = false;
        foreach (var id in members)
        {
            var member = DynamicExecution.Node(context.Plan, id)!;
            if (!rows.TryGetValue(id, out var row) || row.Result is not { } result ||
                row.State != result.Status || row.InvocationId != ExecutionIdentity.ForStep(scope.RunId, id) ||
                row.CapabilityVersionId != member.CapabilityVersionId || row.Input != input)
            {
                throw new DynamicExecutionRejectedException("join_not_ready");
            }

            switch (result.Status)
            {
                case "completed" when result.Output is { } output:
                    outputs.Add(id, output);
                    break;
                case "needs_reconciliation":
                    uncertain = true;
                    break;
                case "failed":
                    break;
                default:
                    throw new DynamicExecutionRejectedException("join_not_ready");
            }
        }

        var failure = outputs.Count == members.Length
            ? null
            : await FailureAsync(connection, transaction, scope, uncertain, ct);
        return new(failure, outputs);
    }

    private static async Task<StepResult> FailureAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        bool uncertain,
        CancellationToken ct)
    {
        if (!uncertain)
        {
            await using var command = Db.Command(connection, transaction, scope, """
                SELECT reserved_usd FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
                """);
            uncertain = (decimal)(await command.ExecuteScalarAsync(ct))! > 0;
        }

        return uncertain
            ? new("needs_reconciliation", null, null, "parallel_outcome_unknown")
            : new("failed", null, null, "parallel_member_failed");
    }
}
