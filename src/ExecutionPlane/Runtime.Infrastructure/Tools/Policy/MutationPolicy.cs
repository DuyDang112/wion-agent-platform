using WionAgent.BuildingBlocks.Domain;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Mutation approval is for exactly one tool and artifact, not a blanket run entitlement.</summary>
internal static class MutationPolicy
{
    internal static async Task<bool> AllowsAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ExecutionScope scope, CompiledNode node, ArtifactReference input, CancellationToken ct)
    {
        if (node.MutationApproval is not { } gate) return false;
        var step = await DynamicStepRows.ReadAsync(c, tx, scope, gate, ct);
        if (step is not { State: "completed", Result.Status: "completed" } ||
            step.Result.Route != node.Id || step.Input != input) return false;
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT EXISTS(SELECT 1 FROM execution.approval_requests
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@gate
                AND decision='approve' AND command_id IS NOT NULL AND decided_at<deadline)
            """, ("gate", gate));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
