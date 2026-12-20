using WionAgent.Runtime.Abstractions.Dynamic;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Infrastructure;

public sealed record PendingModelCall(Guid RunId, Guid CallId, string State, string Accounting, decimal Reserved, DateTimeOffset CreatedAt);
/// <summary>Operator-assisted settlement of authoritative usage. Never redispatch or invent an output.</summary>
public sealed class ReconciliationStore(NpgsqlDataSource db, ExecutionEnvironment env, RunActivityAuthorizer auth)
{
    public async Task<IReadOnlyList<PendingModelCall>> PendingAsync(CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        if (!await auth.CredentialAsync(c, null, env.Scope, "operator", ct)) throw new UnauthorizedAccessException();
        await using var cmd = Db.Command(c, null, env.Scope, Guid.Empty, """
            SELECT run_id,call_id,state,accounting,reserved_usd,created_at FROM execution.model_calls
             WHERE org=@org AND project=@project AND accounting IN ('reserved','pending') ORDER BY created_at LIMIT 100
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<PendingModelCall>();
        while (await r.ReadAsync(ct)) rows.Add(new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetFieldValue<DateTimeOffset>(5)));
        return rows;
    }
    public async Task<Result<Unit>> SettleAsync(Guid run, Guid call, UsageMeasurement usage, string evidence, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(evidence) || evidence.Length > 160 || !usage.IsComplete || usage.CostUsd.HasValue)
            return RuntimeErrors.Fail<Unit>("reconciliation_evidence_required");
        var proof = PublishedCatalog.Digest(JsonSerializer.Serialize(new { evidence, usage }));
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "operator", ct)) return RuntimeErrors.Fail<Unit>("reconciliation_denied", ErrorKind.Forbidden);
        Guid deployment; string runState;
        await using (var cmd = Db.Command(c, tx, env.Scope, run, "SELECT deployment_id,status FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run FOR UPDATE"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return RuntimeErrors.Fail<Unit>("run_missing", ErrorKind.NotFound);
            deployment = r.GetGuid(0); runState = r.GetString(1);
        }
        var scope = new ExecutionScope(env.Scope, run, deployment, "$reconcile", 1, new(null, null)) { InvocationId = ExecutionIdentity.ForStep(run, "$reconcile") };
        if (call == Guid.Empty || runState is "accepted" or "running" or "cancel_requested") return RuntimeErrors.Fail<Unit>("reconciliation_run_active", ErrorKind.Conflict);
        string quoteJson, accounting, state; string? prior; decimal reserved;
        await using (var cmd = Db.Command(c, tx, scope, """
            SELECT quote_json,accounting,state,reserved_usd,reconciliation_evidence
            FROM execution.model_calls WHERE org=@org AND project=@project AND run_id=@run AND call_id=@call FOR UPDATE
            """, ("call", call)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return RuntimeErrors.Fail<Unit>("call_missing", ErrorKind.NotFound);
            quoteJson = r.GetString(0); accounting = r.GetString(1); state = r.GetString(2); reserved = r.GetDecimal(3); prior = r.IsDBNull(4) ? null : r.GetString(4);
        }
        if (prior == proof) return Result<Unit>.Success(default);
        if (accounting is not ("pending" or "reserved")) return RuntimeErrors.Fail<Unit>("reconciliation_conflict", ErrorKind.Conflict);
        // No reconciliation while a sender could still be active; cannot reclaim any send permit.
        await using (var cmd = Db.Command(c, tx, scope, "SELECT EXISTS(SELECT 1 FROM execution.activity_leases WHERE org=@org AND project=@project AND run_id=@run AND pool='agent' AND expires_at>clock_timestamp())"))
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) return RuntimeErrors.Fail<Unit>("reconciliation_sender_active", ErrorKind.Conflict);
        var quote = JsonSerializer.Deserialize<ModelCostQuote>(quoteJson)!;
        var actual = quote.Actual(usage);
        if (!actual.HasValue) return RuntimeErrors.Fail<Unit>("reconciliation_usage_invalid");
        var block = quote.ExceedsBounds(usage) || actual > reserved;
        await using (var cmd = Db.Command(c, tx, scope, """
            UPDATE execution.model_calls SET accounting='settled',actual_usd=@actual,reconciliation_evidence=@proof,
              state=CASE WHEN state='Dispatching' THEN 'UnknownOutcome' ELSE state END,finalized_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND call_id=@call
            """, ("actual", actual.Value), ("proof", proof), ("call", call))) await cmd.ExecuteNonQueryAsync(ct);
        await using (var cmd = Db.Command(c, tx, scope, """
            UPDATE execution.runs SET reserved_usd=reserved_usd-@hold,spent_usd=spent_usd+@actual,blocked=blocked OR @block,revision=revision+1
            WHERE org=@org AND project=@project AND run_id=@run
            """, ("hold", reserved), ("actual", actual.Value), ("block", block))) await cmd.ExecuteNonQueryAsync(ct);
        await HierarchicalBudget.SettleAsync(c, tx, scope, reserved, actual.Value, block, ct);
        await HierarchicalBudget.LedgerAsync(c, tx, scope, call, quote.PriceVersionId, "reconcile", -reserved, actual.Value, proof, ct);
        await tx.CommitAsync(ct); return Result<Unit>.Success(default);
    }
}
