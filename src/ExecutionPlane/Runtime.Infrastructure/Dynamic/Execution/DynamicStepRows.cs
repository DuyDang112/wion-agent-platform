using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal sealed record StepRow(int Attempt, string State, ArtifactReference Input, StepResult? Result);

internal static class DynamicStepRows
{
    internal static async Task<StepRow?> ReadAsync(NpgsqlConnection c, NpgsqlTransaction? tx,
        ExecutionScope scope, string node, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT attempt,state,input_ref,result_json FROM execution.step_executions
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
            """, ("node", node));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        return new(row.GetInt32(0), row.GetString(1),
            JsonSerializer.Deserialize<ArtifactReference>(row.GetString(2))!,
            row.IsDBNull(3) ? null : JsonSerializer.Deserialize<StepResult>(row.GetString(3)));
    }

    internal static async Task<ArtifactReference?> GetPreparedInputAsync(NpgsqlConnection c,
        NpgsqlTransaction? tx, ExecutionScope scope, CancellationToken ct)
    {
        var row = await ReadAsync(c, tx, scope, scope.StepKey, ct);
        return row is { State: "running" } && row.Attempt == scope.AttemptNo ? row.Input : null;
    }

    internal static async Task<ArtifactReference?> ResolveInputAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ExecutionScope scope, WorkflowStart start, string source, CancellationToken ct)
    {
        if (source == "input") return start.Input;
        var sourceRow = await ReadAsync(c, tx, scope, source, ct);
        return sourceRow is { State: "completed", Result.Output: { } output } ? output : null;
    }

    internal static async Task<(string State, string StartJson, string Digest, string? Cursor, string? Result)?>
        LockRunAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope scope, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT status,start_json,manifest_digest,dynamic_next,result_json
            FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
                AND deployment_id=@deployment FOR UPDATE
            """, ("deployment", scope.DeploymentId));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct)
            ? (row.GetString(0), row.GetString(1), row.GetString(2), row.IsDBNull(3) ? null : row.GetString(3),
                row.IsDBNull(4) ? null : row.GetString(4))
            : null;
    }
}
