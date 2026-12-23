using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Infrastructure;

public sealed partial class PostgresOutbox
{
    public async Task<IReadOnlyList<ProjectionCandidate>> CandidatesAsync(CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "dispatch", ct))
            throw new UnauthorizedAccessException();
        var fence = Guid.NewGuid();
        await using var cmd = Db.Command(c, tx, env.Scope, Guid.Empty, """
            WITH candidate AS (
                SELECT org,project,run_id FROM execution.runs
                WHERE org=@org AND project=@project AND temporal_run_id IS NOT NULL
                  AND status IN ('accepted','running','cancel_requested')
                  AND (projection_lease_until IS NULL OR projection_lease_until<=clock_timestamp())
                  AND (projection_checked_at IS NULL OR projection_checked_at<=clock_timestamp()-interval '2 seconds')
                ORDER BY projection_checked_at NULLS FIRST,created_at LIMIT 4 FOR UPDATE SKIP LOCKED
            )
            UPDATE execution.runs r SET projection_lease=@fence,projection_lease_until=clock_timestamp()+interval '45 seconds'
            FROM candidate c WHERE r.org=c.org AND r.project=c.project AND r.run_id=c.run_id
            RETURNING r.run_id,r.temporal_run_id
            """, ("fence", fence));
        var rows = new List<ProjectionCandidate>();
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct))
                rows.Add(new(reader.GetGuid(0), reader.GetString(1), fence));
        await tx.CommitAsync(ct);
        return rows;
    }

    public async Task MarkCheckedAsync(ProjectionCandidate candidate, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        if (!await auth.CredentialAsync(c, null, env.Scope, "dispatch", ct))
            throw new UnauthorizedAccessException();
        await using var cmd = Db.Command(c, null, env.Scope, candidate.RunId, """
            UPDATE execution.runs SET projection_checked_at=clock_timestamp(),projection_lease=NULL,projection_lease_until=NULL
            WHERE org=@org AND project=@project AND run_id=@run AND projection_lease=@fence
            """, ("fence", candidate.Fence));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ObserveTerminalAsync(ProjectionCandidate candidate, WorkflowSnapshot observation, CancellationToken ct)
    {
        if (observation.Status is not (RunStatus.Completed or RunStatus.Failed or RunStatus.Canceled or RunStatus.TimedOut))
        {
            await MarkCheckedAsync(candidate, ct);
            return;
        }
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "dispatch", ct))
            throw new UnauthorizedAccessException();
        var run = observation.Handle.RunId;
        if (candidate.RunId != run || candidate.EngineRunId != observation.Handle.TemporalRunId)
            return;
        string state;
        decimal held;
        bool receiptUncertain;
        await using (var cmd = Db.Command(c, tx, env.Scope, run, """
            SELECT status,reserved_usd,EXISTS(SELECT 1 FROM execution.tool_calls t
              WHERE t.org=@org AND t.project=@project AND t.run_id=@run AND t.state IN ('dispatching','unknown'))
              OR EXISTS(SELECT 1 FROM execution.step_executions s
                WHERE s.org=@org AND s.project=@project AND s.run_id=@run AND s.state='needs_reconciliation')
            FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
            AND temporal_run_id=@engine AND projection_lease=@fence AND projection_lease_until>clock_timestamp() FOR UPDATE
            """, ("engine", candidate.EngineRunId), ("fence", candidate.Fence)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct))
                return;
            state = r.GetString(0);
            held = r.GetDecimal(1);
            receiptUncertain = r.GetBoolean(2);
        }
        if (state is not ("accepted" or "running" or "cancel_requested"))
            return;
        // A completed engine without a verified FinishRun result is not successful business output.
        var status = receiptUncertain || held > 0 || observation.Status == RunStatus.Completed ? "needs_reconciliation" :
            state == "cancel_requested" || observation.Status == RunStatus.Canceled ? "canceled" : "failed";
        var result = new WorkflowExecutionResult(run, status, null, status == "canceled" ? "run_canceled" : "engine_terminal_without_finalization");
        await using (var cmd = Db.Command(c, tx, env.Scope, run, """
            UPDATE execution.runs SET status=@status,dynamic_next=NULL,result_json=@result,finished_at=clock_timestamp(),revision=revision+1,projection_lease=NULL,projection_lease_until=NULL
            WHERE org=@org AND project=@project AND run_id=@run
            """, ("status", status), ("result", JsonSerializer.Serialize(result))))
            await cmd.ExecuteNonQueryAsync(ct);
        await ProjectInterruptedStepsAsync(c, tx, run, status, result.ErrorCode!, ct);
        await tx.CommitAsync(ct);
    }

    private async Task ProjectInterruptedStepsAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        Guid run, string status, string error, CancellationToken ct)
    {
        var result = new StepResult(status, null, null, error);
        await using var cmd = Db.Command(c, tx, env.Scope, run, """
            UPDATE execution.step_executions SET state=@status,result_json=@result,finished_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND state='running'
            """, ("status", status), ("result", JsonSerializer.Serialize(result)));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
