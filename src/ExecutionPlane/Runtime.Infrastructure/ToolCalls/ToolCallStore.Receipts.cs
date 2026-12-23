using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Transactions;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

internal sealed partial class ToolCallStore
{
    private static async Task<Result<ToolClaim>> ReplayAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ToolInvocation invocation,
        ToolDispatch dispatch,
        ToolCallRow prior,
        CancellationToken ct)
    {
        if (!MatchesReceipt(prior, invocation, dispatch))
        {
            return Denied<ToolClaim>();
        }

        if (prior.State != "confirmed")
        {
            await SetUnknownAsync(connection, transaction, invocation.Scope, ct);
            await transaction.CommitAsync(ct);
        }

        return Result<ToolClaim>.Success(new(false, prior.Output));
    }

    internal static async Task<ToolCallRow?> ReadAsync(
        NpgsqlConnection c,
        NpgsqlTransaction? tx,
        ExecutionScope scope,
        CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT invocation_id,capability_version,input_digest,handler_key,mutation,dispatch_attempt,state,output_ref,request_fingerprint
            FROM execution.tool_calls WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
            """, ("node", scope.StepKey));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new(
            reader.GetGuid(0),
            reader.GetGuid(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetBoolean(4),
            reader.GetInt32(5),
            reader.GetString(6),
            reader.IsDBNull(7) ? null : JsonSerializer.Deserialize<ArtifactReference>(reader.GetString(7)),
            reader.IsDBNull(8) ? null : reader.GetString(8));
    }

    private static async Task SetUnknownAsync(NpgsqlConnection c, NpgsqlTransaction tx, ExecutionScope scope, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            UPDATE execution.tool_calls SET state='unknown',finished_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node AND state='dispatching'
            """, ("node", scope.StepKey));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task MarkUnknownAsync(
        ExecutionScope scope,
        CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await PostgresTransactionRunner.RunAsync(c, async (tx, token) =>
        {
            if (!await PostgresRunStore.IsActiveAsync(c, tx, scope, true, token) ||
                !await auth.CheckDbAsync(c, tx, scope, token))
            {
                return false;
            }

            var row = await ReadAsync(c, tx, scope, token);
            if (row?.Attempt != scope.AttemptNo)
            {
                return false;
            }

            await SetUnknownAsync(c, tx, scope, token);
            return true;
        }, ct);
    }
}
