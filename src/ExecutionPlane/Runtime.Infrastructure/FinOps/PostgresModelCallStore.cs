using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Serializes every mutation for one run via its row lock. No provider I/O in SQL.</summary>
public sealed class PostgresModelCallStore(NpgsqlDataSource db, ArtifactCrypto crypto, PublishedCatalog catalog, RunActivityAuthorizer auth, ExecutionEnvironment environment) : IModelCallStore
{
    internal sealed record Row(ModelCallReceipt Receipt, Guid Fence, string QuoteJson, decimal Reserved, int DispatchAttempt);
    internal static async Task<Row?> ReadRowAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ExecutionScope scope, Guid call, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT fingerprint,state,result_json,failure_json,fence,quote_json,reserved_usd,dispatch_attempt
            FROM execution.model_calls WHERE org=@org AND project=@project AND run_id=@run AND call_id=@call
            """, ("call", call));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var receipt = new ModelCallReceipt(r.GetString(0), Enum.Parse<ModelCallState>(r.GetString(1)),
            r.IsDBNull(2) ? null : JsonSerializer.Deserialize<ModelResult>(r.GetString(2)),
            r.IsDBNull(3) ? null : JsonSerializer.Deserialize<Error>(r.GetString(3)));
        return new(receipt, r.GetGuid(4), r.GetString(5), r.GetDecimal(6), r.GetInt32(7));
    }

    public async Task<Result<ModelCallReceipt?>> ReadAsync(ExecutionScope scope, Guid callId, CancellationToken ct)
    {
        if (!Valid(scope, callId)) return RuntimeErrors.Fail<ModelCallReceipt?>("model_scope_denied", ErrorKind.Forbidden);
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        if (!await auth.CheckDbAsync(c, null, scope, ct))
            return RuntimeErrors.Fail<ModelCallReceipt?>("model_scope_denied", ErrorKind.Forbidden);
        return Result<ModelCallReceipt?>.Success((await ReadRowAsync(c, null, scope, callId, ct))?.Receipt);
    }

    public async Task<Result<ModelCallAdmission>> ClaimAsync(ModelRequest request, string fingerprint, ModelCostQuote quote, CancellationToken ct)
    {
        var s = request.Scope;
        if (!Valid(s, request.CallId) || request.Slot is < 0 or > 1 ||
            request.CallId != ExecutionIdentity.Call(s, request.Slot) || request.BudgetAccountId != s.RunId
            || request.Input.ArtifactId != ExecutionIdentity.ModelInput(s, request.Slot) || fingerprint.Length != 64)
            return RuntimeErrors.Fail<ModelCallAdmission>("model_claim_denied", ErrorKind.Forbidden);
        await using var c = await Db.OpenAsync(db, s.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var settings = await ProjectExecutionPolicy.ReadAsync(c, tx, s.Project, false, ct);
        if (!await PostgresRunStore.IsActiveAsync(c, tx, s, true, ct) || !await auth.CheckDbAsync(c, tx, s, ct))
            return RuntimeErrors.Fail<ModelCallAdmission>("model_scope_denied", ErrorKind.Forbidden);

        var pin = await catalog.ReadAsync(c, tx, s.Project, s.DeploymentId, ct);
        if (!pin.IsSuccess) return Result<ModelCallAdmission>.Failure(pin.Error!);
        var modelPin = pin.Value.ForStep(s.StepKey);
        if (modelPin.Manifest.ModelVersionId != request.ModelVersionId || modelPin.Price != quote
            || request.MaxOutputTokens != modelPin.Model.MaxOutputTokens)
            return RuntimeErrors.Fail<ModelCallAdmission>("model_claim_pin_denied", ErrorKind.Forbidden);
        await using (var check = Db.Command(c, tx, s, "SELECT manifest_digest FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run"))
            if ((string?)await check.ExecuteScalarAsync(ct) != pin.Value.Digest)
                return RuntimeErrors.Fail<ModelCallAdmission>("model_claim_pin_denied", ErrorKind.Forbidden);
        if (pin.Value.Manifest.Plan is { } plan)
        {
            if (DynamicExecution.Node(plan, s.StepKey) is not { Type: "agent" } node ||
                await DynamicStepRows.GetPreparedInputAsync(c, tx, s, ct) is null ||
                !await AgentKnowledgeAccess.AllowsContextAsync(c, tx, s, plan, node, ct) ||
                node.ConversationMemory && !(await ConversationMemory.ReadAsync(crypto, c, tx, s, ct)).IsSuccess)
                return RuntimeErrors.Fail<ModelCallAdmission>("model_node_denied", ErrorKind.Forbidden);
            if (request.Slot == 1)
            {
                var tool = await ToolCallStore.ReadAsync(c, tx, s, ct);
                var inputRef = await DynamicStepRows.GetPreparedInputAsync(c, tx, s, ct);
                if (node.FunctionVersionId is null ||
                    !await AgentFunctionReceipt.HasIntentAsync(crypto, c, tx, s, ct) ||
                    tool is not { State: "confirmed", Mutation: false } || tool.Capability != node.FunctionVersionId ||
                    tool.Invocation != s.InvocationId || tool.InputDigest != inputRef?.Sha256)
                    return RuntimeErrors.Fail<ModelCallAdmission>("model_function_receipt_denied", ErrorKind.Forbidden);
            }
        }
        var existing = await ReadRowAsync(c, tx, s, request.CallId, ct);
        if (existing is not null)
            return existing.Receipt.Fingerprint == fingerprint
                ? Result<ModelCallAdmission>.Success(new ExistingCall(existing.Receipt))
                : RuntimeErrors.Fail<ModelCallAdmission>("model_call_conflict", ErrorKind.Conflict);

        if (settings is null || !settings.Allows(modelPin.Model.Provider) ||
            !await ModelRegistry.EnabledAsync(c, tx, s.Project, request.ModelVersionId, ct) ||
            !await ModelRegistry.ProviderEnabledAsync(c, tx, s.Project, modelPin.Model.Provider, ct))
            return RuntimeErrors.Fail<ModelCallAdmission>("project_model_disabled", ErrorKind.Forbidden);

        if (pin.Value.Manifest.Plan is { } dynamicPlan)
        {
            await using var cap = Db.Command(c, tx, s,
                "SELECT count(*) FROM execution.model_calls WHERE org=@org AND project=@project AND run_id=@run");
            if ((long)(await cap.ExecuteScalarAsync(ct))! >= dynamicPlan.MaxModelCalls)
                return RuntimeErrors.Fail<ModelCallAdmission>("model_call_cap_exceeded", ErrorKind.BudgetExceeded);
        }
        var input = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, s.Project, s.RunId, request.Input.ArtifactId, ct);
        if (input is not { } wire || wire.Reference != request.Input || wire.Kind != "model_input")
            return RuntimeErrors.Fail<ModelCallAdmission>("model_input_unverified", ErrorKind.Forbidden);

        await using (var reserve = Db.Command(c, tx, s, """
            UPDATE execution.runs SET reserved_usd=reserved_usd+@cost
            WHERE org=@org AND project=@project AND run_id=@run AND NOT blocked
                AND spent_usd+reserved_usd+@cost<=budget_limit
            """, ("cost", quote.MaximumUsd)))
            if (await reserve.ExecuteNonQueryAsync(ct) != 1)
                return RuntimeErrors.Fail<ModelCallAdmission>("run_budget_exceeded", ErrorKind.BudgetExceeded);

        if (!await HierarchicalBudget.ReserveAsync(c, tx, s, quote.MaximumUsd, ct))
            return RuntimeErrors.Fail<ModelCallAdmission>("hierarchical_budget_exceeded", ErrorKind.BudgetExceeded);
        var fence = Guid.NewGuid();
        await using (var insert = Db.Command(c, tx, s, """
            INSERT INTO execution.model_calls(org,project,run_id,call_id,invocation_id,fingerprint,fence,price_version,
                quote_json,state,accounting,reserved_usd,dispatch_attempt)
            VALUES(@org,@project,@run,@call,@invocation,@fingerprint,@fence,@price,@quote,'Dispatching','reserved',@cost,@attempt)
            """, ("call", request.CallId), ("invocation", s.InvocationId), ("fingerprint", fingerprint), ("fence", fence),
            ("price", quote.PriceVersionId), ("quote", JsonSerializer.Serialize(quote)), ("cost", quote.MaximumUsd), ("attempt", s.AttemptNo)))
            await insert.ExecuteNonQueryAsync(ct);

        try
        {
            await HierarchicalBudget.LedgerAsync(c, tx, s, request.CallId, quote.PriceVersionId, "reserve", quote.MaximumUsd, 0, null, ct);
        }
        catch (PostgresException ex) when (ex.SqlState == "W1901")
        {
            // The entire reservation, permit and ledger transaction is rolled back.
            return RuntimeErrors.Fail<ModelCallAdmission>("monthly_budget_exceeded", ErrorKind.BudgetExceeded);
        }
        await tx.CommitAsync(ct);
        // Only this successful new claim may enter provider code. Lost ACK -> no sender.
        return Result<ModelCallAdmission>.Success(new SendGranted(new(s, request.CallId, fence, quote)));
    }

    public Task<Result<Unit>> CompleteAsync(ModelDispatchPermit permit, ModelResult result, Error? rejection, bool overBound, CancellationToken ct) =>
        FinalizeAsync(permit, result, rejection, overBound, "complete", ct);

    public Task<Result<Unit>> AbortBeforeSendAsync(ModelDispatchPermit permit, Error error, CancellationToken ct) =>
        FinalizeAsync(permit, null, error, false, "abort", ct);

    public Task<Result<Unit>> MarkUnknownAsync(ModelDispatchPermit permit, CancellationToken ct) =>
        FinalizeAsync(permit, null, null, false, "unknown", ct);

    private async Task<Result<Unit>> FinalizeAsync(ModelDispatchPermit permit, ModelResult? result, Error? error,
        bool overBound, string operation, CancellationToken ct)
    {
        var s = permit.Scope;
        if (!Valid(s, permit.CallId) || s.Project != environment.Scope || environment.Pool != "agent")
            return RuntimeErrors.Fail<Unit>("model_permit_denied", ErrorKind.Forbidden);
        await using var c = await Db.OpenAsync(db, s.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        // Accounting remains available after cancellation/terminal run; still scope and fence bound.
        await using (var l = Db.Command(c, tx, s, """
            SELECT 1 FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
            AND deployment_id=@deployment FOR UPDATE
            """, ("deployment", s.DeploymentId)))
            if (await l.ExecuteScalarAsync(ct) is null) return RuntimeErrors.Fail<Unit>("model_permit_denied", ErrorKind.Forbidden);
        var row = await ReadRowAsync(c, tx, s, permit.CallId, ct);
        if (row is null || row.Fence != permit.Fence || row.QuoteJson != JsonSerializer.Serialize(permit.Quote))
            return RuntimeErrors.Fail<Unit>("model_permit_denied", ErrorKind.Forbidden);

        if (row.Receipt.State != ModelCallState.Dispatching)
            return operation == "unknown"
                ? Result<Unit>.Success(default)
                : RuntimeErrors.Fail<Unit>("model_receipt_finalized", ErrorKind.Conflict);

        // No claimed provider error is assumed to be free. Only a proven pre-send abort releases.
        decimal? actual = operation == "abort" ? 0m : result is null ? null : permit.Quote.Actual(result.Usage);
        var release = actual.HasValue;
        var state = operation switch
        {
            "unknown" => ModelCallState.UnknownOutcome,
            "abort" => ModelCallState.Failed,
            _ when error is not null => ModelCallState.Failed,
            _ => ModelCallState.Succeeded
        };
        var accounting = operation == "abort" ? "released" : release ? "settled" : "pending";
        await using (var cmd = Db.Command(c, tx, s, """
            UPDATE execution.model_calls SET state=@state,accounting=@accounting,
                actual_usd=CASE WHEN @known THEN @actual ELSE NULL END,
                result_json=NULLIF(@result,''),failure_json=NULLIF(@error,''),finalized_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND call_id=@call AND fence=@fence AND state='Dispatching'
            """, ("state", state.ToString()), ("accounting", accounting), ("known", release), ("actual", actual ?? 0m),
            ("result", result is null ? "" : JsonSerializer.Serialize(result)), ("error", error is null ? "" : JsonSerializer.Serialize(error)),
            ("call", permit.CallId), ("fence", permit.Fence)))
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InvalidOperationException("Lost model-call fence.");

        await using (var cmd = Db.Command(c, tx, s, """
            UPDATE execution.runs SET reserved_usd=reserved_usd-@release,spent_usd=spent_usd+@actual,
                blocked=blocked OR @block
            WHERE org=@org AND project=@project AND run_id=@run
            """, ("release", release ? row.Reserved : 0m), ("actual", actual ?? 0m),
            ("block", overBound || actual > row.Reserved)))
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InvalidOperationException("Missing budget account.");

        await HierarchicalBudget.SettleAsync(c, tx, s, release ? row.Reserved : 0m, actual ?? 0m, overBound || actual > row.Reserved, ct);
        await HierarchicalBudget.LedgerAsync(c, tx, s, permit.CallId, permit.Quote.PriceVersionId,
            operation == "abort" ? "release" : release ? "settle" : "pending", release ? -row.Reserved : 0m, actual ?? 0m, null, ct);
        await tx.CommitAsync(ct);
        return Result<Unit>.Success(default);
    }

    private static bool Valid(ExecutionScope s, Guid call) =>
        DynamicExecution.IsScope(s) && (call == ExecutionIdentity.Call(s) || call == ExecutionIdentity.Call(s, 1));
}
