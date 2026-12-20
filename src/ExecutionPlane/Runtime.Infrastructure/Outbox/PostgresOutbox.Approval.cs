using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Infrastructure;

public sealed partial class PostgresOutbox
{
    public async Task<ApprovalNotice?> ReadApprovalNoticeAsync(OutboxLease lease, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        if (!await auth.CredentialAsync(c, null, env.Scope, "dispatch", ct)) throw new UnauthorizedAccessException();
        await using var cmd = Db.Command(c, null, env.Scope, lease.RunId, """
            SELECT a.node_id FROM execution.approval_requests a
            JOIN execution.outbox o USING(org,project,run_id,command_id)
            WHERE a.org=@org AND a.project=@project AND a.run_id=@run AND a.command_id=@command
              AND o.state='pending' AND o.lease=@fence AND o.lease_until>clock_timestamp()
              AND o.kind IN ('approval_signal','approval_update') AND a.decision IN ('approve','reject')
            """, ("command", lease.CommandId), ("fence", lease.Fence));
        return await cmd.ExecuteScalarAsync(ct) is string node ? new(node, lease.CommandId) : null;
    }
}
