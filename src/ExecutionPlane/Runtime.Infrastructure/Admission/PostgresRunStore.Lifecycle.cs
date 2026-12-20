using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

public sealed partial class PostgresRunStore
{
    public async Task<Result<Unit>> CancelAsync(Guid runId, Guid commandId, CancellationToken ct)
    {
        if (commandId == Guid.Empty) return RuntimeErrors.Fail<Unit>("cancel_id_required");
        await using var c = await Db.OpenAsync(db, environment.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, environment.Scope, "operator", ct)) return RuntimeErrors.Fail<Unit>("cancel_denied", ErrorKind.Forbidden);
        string state; Guid? previous;
        await using (var cmd = Db.Command(c, tx, environment.Scope, runId, "SELECT status,cancel_command FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run FOR UPDATE"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return RuntimeErrors.Fail<Unit>("run_missing", ErrorKind.NotFound);
            state = r.GetString(0); previous = r.IsDBNull(1) ? null : r.GetGuid(1);
        }
        if (previous == commandId) return Result<Unit>.Success(default);
        if (previous.HasValue || state is not ("accepted" or "running")) return RuntimeErrors.Fail<Unit>("cancel_conflict", ErrorKind.Conflict);
        await using (var command = Db.Command(c, tx, environment.Scope, runId, """
            SELECT EXISTS(SELECT 1 FROM execution.outbox WHERE org=@org AND project=@project AND run_id=@run AND command_id=@command)
            """, ("command", commandId)))
            if ((bool)(await command.ExecuteScalarAsync(ct))!) return RuntimeErrors.Fail<Unit>("cancel_conflict", ErrorKind.Conflict);
        await using (var cmd = Db.Command(c, tx, environment.Scope, runId, """
            UPDATE execution.runs SET status='cancel_requested',cancel_command=@command,revision=revision+1
            WHERE org=@org AND project=@project AND run_id=@run
            """, ("command", commandId))) await cmd.ExecuteNonQueryAsync(ct);
        await using (var cmd = Db.Command(c, tx, environment.Scope, runId, """
            INSERT INTO execution.outbox(org,project,run_id,command_id,kind,sequence_no)
            SELECT @org,@project,@run,@command,'cancel',COALESCE(MAX(sequence_no),0)+1 FROM execution.outbox WHERE org=@org AND project=@project AND run_id=@run
            """, ("command", commandId))) await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct); return Result<Unit>.Success(default);
    }

}
