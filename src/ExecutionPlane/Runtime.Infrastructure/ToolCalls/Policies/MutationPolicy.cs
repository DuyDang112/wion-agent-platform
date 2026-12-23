using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Tools;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>
/// Verifies the approved tool edge and input under the caller's transaction.
/// </summary>
internal static class MutationPolicy
{
    internal static async Task<bool> AllowsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        CompiledNode node,
        ArtifactReference input,
        CancellationToken ct)
    {
        if (node.MutationApproval is not { } gate)
        {
            return false;
        }

        var step = await DynamicStepRows.ReadAsync(connection, transaction, scope, gate, ct);
        var matchesApproval = MutationDispatchPolicy.MatchesApprovedEdge(
            step?.State,
            step?.Result,
            step?.Input,
            node.Id,
            input);
        if (!matchesApproval)
        {
            return false;
        }

        await using var cmd = Db.Command(connection, transaction, scope, """
            SELECT EXISTS(SELECT 1 FROM execution.approval_requests
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@gate
                AND decision='approve' AND command_id IS NOT NULL AND decided_at<deadline)
            """, ("gate", gate));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
