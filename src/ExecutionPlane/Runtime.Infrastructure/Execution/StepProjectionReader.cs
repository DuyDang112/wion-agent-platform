using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

public sealed record StepProjection(string NodeId, Guid InvocationId, int Attempt, string State,
    Guid? CapabilityVersionId, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);

public sealed class StepProjectionReader(NpgsqlDataSource db, ExecutionEnvironment environment, RunActivityAuthorizer auth)
{
    public async Task<IReadOnlyList<StepProjection>> ReadAsync(Guid run, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, environment.Scope, ct);
        if (!await auth.CredentialAsync(c, null, environment.Scope, "operator", ct))
            throw new UnauthorizedAccessException();
        await using var cmd = Db.Command(c, null, environment.Scope, run, """
            SELECT node_id,invocation_id,attempt,state,capability_version,created_at,finished_at
            FROM execution.step_executions WHERE org=@org AND project=@project AND run_id=@run
            UNION ALL
            SELECT fork_id,NULL::uuid,0,'completed',NULL::uuid,activated_at,activated_at
            FROM execution.parallel_activations WHERE org=@org AND project=@project AND run_id=@run
            ORDER BY created_at,node_id LIMIT 32
            """);
        await using var row = await cmd.ExecuteReaderAsync(ct);
        var result = new List<StepProjection>();
        while (await row.ReadAsync(ct))
        {
            var node = row.GetString(0);
            result.Add(new(
                node,
                row.IsDBNull(1) ? ExecutionIdentity.ForStep(run, node) : row.GetGuid(1),
                row.GetInt32(2),
                row.GetString(3),
                row.IsDBNull(4) ? null : row.GetGuid(4),
                row.GetFieldValue<DateTimeOffset>(5),
                row.IsDBNull(6) ? null : row.GetFieldValue<DateTimeOffset>(6)));
        }
        return result;
    }
}
