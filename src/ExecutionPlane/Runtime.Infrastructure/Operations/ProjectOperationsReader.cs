using Npgsql;

namespace WionAgent.Runtime.Infrastructure;

public sealed record ProjectOperationsSnapshot(int ActiveRuns, int PendingCommands, int DeadCommands, int PendingModelCalls,
    DateTimeOffset? OldestPendingCommand, DateTimeOffset? OldestPendingModelCall, bool CountsCapped);

public sealed class ProjectOperationsReader(NpgsqlDataSource db, ExecutionEnvironment environment, RunActivityAuthorizer auth)
{
    public async Task<ProjectOperationsSnapshot> ReadAsync(CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, environment.Scope, ct);
        if (!await auth.CredentialAsync(c, null, environment.Scope, "operator", ct)) throw new UnauthorizedAccessException();
        // Only unresolved rows; bounded samples for large tenant backlogs. No raw content.
        await using var cmd = Db.Command(c, null, environment.Scope, Guid.Empty, """
            WITH pending AS (
              SELECT created_at FROM execution.outbox WHERE org=@org AND project=@project AND state='pending'
              ORDER BY created_at LIMIT 10001
            ), dead AS (
              SELECT 1 FROM execution.outbox WHERE org=@org AND project=@project AND state='dead' LIMIT 10001
            ), models AS (
              SELECT created_at FROM execution.model_calls WHERE org=@org AND project=@project AND accounting IN ('reserved','pending')
              ORDER BY created_at LIMIT 10001
            ), active AS (
              SELECT 1 FROM execution.runs WHERE org=@org AND project=@project AND status IN ('accepted','running','cancel_requested') LIMIT 10001
            )
            SELECT (SELECT count(*) FROM active), (SELECT count(*) FROM pending), (SELECT count(*) FROM dead),
                (SELECT count(*) FROM models), (SELECT min(created_at) FROM pending), (SELECT min(created_at) FROM models)
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        var counts = Enumerable.Range(0, 4).Select(i => (int)r.GetInt64(i)).ToArray();
        return new(Math.Min(10000, counts[0]), Math.Min(10000, counts[1]), Math.Min(10000, counts[2]), Math.Min(10000, counts[3]),
            r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4), r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5), counts.Any(n => n > 10000));
    }
}
