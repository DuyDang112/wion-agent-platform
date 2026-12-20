using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.BuildingBlocks.Domain;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Atomic fork activation, all-settled join and typed mapping (no external I/O under the lock).</summary>
public sealed class GraphControlExecutor(NpgsqlDataSource db, ArtifactCrypto crypto,
    PublishedCatalog catalog, RunActivityAuthorizer auth)
{
    public async Task<StepResult> ExecuteAsync(DynamicNodeRequest request, ExecutionScope scope, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var context = await new ControlNodeReader(catalog, auth).ReadAsync(c, tx, request, scope, ct);
        if (context.Node.Type is not ("parallel" or "map" or "join"))
            throw new DynamicExecutionRejectedException("graph_control_denied");
        if (context.Existing?.Result is { } prior) return prior;

        await ControlStepWriter.OpenAsync(c, tx, scope, context.Input, ct);
        var failure = context.Node.Type == "join"
            ? await JoinFailureAsync(c, tx, scope, context, ct) : null;
        StepResult result;
        if (failure is not null) result = failure;
        else if (context.Node.Type == "parallel")
            result = new("completed", null, null, null);
        else
            result = new("completed", await new ArtifactProjection(crypto).MapAsync(c, tx, scope,
                request.Start, context.Node, ct), null, null);

        await ControlStepWriter.CompleteAsync(c, tx, scope, result,
            result.Status == "completed" ? context.Node.Next : null, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static async Task<StepResult?> JoinFailureAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ExecutionScope scope, ControlNodeContext context, CancellationToken ct)
    {
        var failed = false;
        var uncertain = false;
        foreach (var member in ParallelReadiness.Members(context.Plan, context.Node.Id))
        {
            var row = await DynamicStepRows.ReadAsync(c, tx, scope, member, ct);
            if (row?.Result is not { } result || result.Status is not ("completed" or "failed" or "needs_reconciliation"))
                throw new DynamicExecutionRejectedException("join_not_ready");
            failed |= result.Status != "completed";
            uncertain |= result.Status == "needs_reconciliation";
        }
        if (!failed) return null;
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT reserved_usd FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
            """);
        uncertain |= (decimal)(await cmd.ExecuteScalarAsync(ct))! > 0;
        return uncertain ? new("needs_reconciliation", null, null, "parallel_outcome_unknown")
            : new("failed", null, null, "parallel_member_failed");
    }
}
