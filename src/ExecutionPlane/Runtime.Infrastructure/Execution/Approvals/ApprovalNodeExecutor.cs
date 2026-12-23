using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Core;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>
/// Opens and resolves approval gates in transactions tied to the current activity lease.
/// </summary>
public sealed class ApprovalNodeExecutor(
    NpgsqlDataSource db,
    PublishedCatalog catalog,
    RunActivityAuthorizer auth)
{
    public async Task<ApprovalObservation> OpenAsync(DynamicNodeRequest request, ExecutionScope scope, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var context = await new ControlNodeReader(catalog, auth).ReadAsync(c, tx, request, scope, ct);
        if (context.Node.Type != "approval")
            throw new DynamicExecutionRejectedException("approval_pin_denied");
        if (context.Existing?.Result is null)
            await ControlStepWriter.OpenAsync(c, tx, scope, context.Input, ct);
        await using (var insert = Db.Command(c, tx, scope, """
            INSERT INTO execution.approval_requests(org,project,run_id,node_id,deadline)
            VALUES(@org,@project,@run,@node,clock_timestamp()+make_interval(secs=>@seconds))
            ON CONFLICT DO NOTHING
            """, ("node", scope.StepKey), ("seconds", context.Node.ApprovalTimeoutSeconds!.Value)))
            await insert.ExecuteNonQueryAsync(ct);
        var (deadline, _) = await ReadAsync(c, tx, scope, ct);
        await tx.CommitAsync(ct);
        return new(deadline, context.Existing?.Result);
    }

    public async Task<ApprovalObservation> ResolveAsync(
        DynamicNodeRequest request,
        ExecutionScope scope,
        CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var context = await new ControlNodeReader(catalog, auth).ReadAsync(c, tx, request, scope, ct);
        if (context.Node.Type != "approval")
            throw new DynamicExecutionRejectedException("approval_pin_denied");
        await using (var timeout = Db.Command(c, tx, scope, """
            UPDATE execution.approval_requests SET decision='timeout',decided_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
                AND decision IS NULL AND deadline<=clock_timestamp()
            """, ("node", scope.StepKey)))
            await timeout.ExecuteNonQueryAsync(ct);
        var (deadline, decision) = await ReadAsync(c, tx, scope, ct);
        if (context.Existing?.Result is { } prior)
            return new(deadline, prior);
        if (decision is null)
        {
            await tx.CommitAsync(ct);
            return new(deadline, null);
        }
        // Different activity phase: the current resolve lease is authoritative, not the old open attempt.
        await using (var update = Db.Command(c, tx, scope, """
            UPDATE execution.step_executions SET attempt=@attempt
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node AND state='running'
            """, ("attempt", scope.AttemptNo), ("node", scope.StepKey)))
            if (await update.ExecuteNonQueryAsync(ct) != 1)
                throw new DynamicExecutionRejectedException("approval_receipt_missing");
        var result = ApprovalResolution.ToStepResult(context.Node, decision);
        await ControlStepWriter.CompleteAsync(c, tx, scope, context, result, result.Route, ct);
        await tx.CommitAsync(ct);
        return new(deadline, result);
    }

    private static async Task<(DateTimeOffset Deadline, string? Decision)> ReadAsync(NpgsqlConnection c,
        NpgsqlTransaction tx, ExecutionScope scope, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT deadline,decision FROM execution.approval_requests
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
            """, ("node", scope.StepKey));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            throw new DynamicExecutionRejectedException("approval_missing");
        return (reader.GetFieldValue<DateTimeOffset>(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }
}
