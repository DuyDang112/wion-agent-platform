using Npgsql;

namespace WionAgent.Runtime.Infrastructure;

public sealed record ToolCallProjection(Guid RunId, string NodeId, Guid CapabilityVersion, string Handler,
    bool Mutation, string State, DateTimeOffset CreatedAt, string ActionKey, string? ReconciledOutcome);

public sealed class ToolCallProjectionReader(NpgsqlDataSource db, ExecutionEnvironment env, RunActivityAuthorizer auth)
{
    public async Task<IReadOnlyList<ToolCallProjection>> ReadAsync(Guid? run, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        if (!await auth.CredentialAsync(c, null, env.Scope, "operator", ct)) throw new UnauthorizedAccessException();
        await using var cmd = Db.Command(c, null, env.Scope, run ?? Guid.Empty, """
            SELECT t.run_id,t.node_id,t.capability_version,t.handler_key,t.mutation,t.state,t.created_at,t.invocation_id,r.outcome
            FROM execution.tool_calls t LEFT JOIN execution.tool_reconciliation r USING(org,project,run_id,node_id)
            WHERE t.org=@org AND t.project=@project
              AND (CASE WHEN @run=CAST('00000000-0000-0000-0000-000000000000' AS uuid)
                  THEN t.state IN ('dispatching','unknown') AND r.outcome IS NULL ELSE t.run_id=@run END)
            ORDER BY t.created_at LIMIT 100
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<ToolCallProjection>();
        while (await r.ReadAsync(ct))
        {
            var id = r.GetGuid(0);
            rows.Add(new(id, r.GetString(1), r.GetGuid(2), r.GetString(3), r.GetBoolean(4),
                r.GetString(5), r.GetFieldValue<DateTimeOffset>(6),
                $"wion:{env.Scope.OrganizationId:N}:{env.Scope.ProjectId:N}:{id:N}:{r.GetGuid(7):N}",
                r.IsDBNull(8) ? null : r.GetString(8)));
        }
        return rows;
    }
}
