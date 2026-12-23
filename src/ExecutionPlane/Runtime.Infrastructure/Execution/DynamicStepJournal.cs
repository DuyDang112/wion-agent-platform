using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Core;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>
/// Commits the verified step result and cursor atomically under the current run lock and lease.
/// </summary>
public sealed class DynamicStepJournal(
    NpgsqlDataSource db,
    ArtifactCrypto crypto,
    PublishedCatalog catalog,
    RunActivityAuthorizer auth) : IStepCompletion
{
    public Task<Result<StepResult>> CompleteAsync(
        ExecutionScope scope,
        StepResult result,
        CancellationToken ct,
        PreparedTask? prepared = null) =>
        CompleteAsync(scope, result, ct, prepared, null);

    Task<Result<StepResult>> IStepCompletion.CompleteAsync(
        ExecutionScope scope,
        StepResult result,
        CancellationToken ct,
        PreparedTask? prepared,
        string? pureOutputJson) =>
        CompleteAsync(scope, result, ct, prepared, pureOutputJson);

    internal async Task<Result<StepResult>> CompleteAsync(
        ExecutionScope scope,
        StepResult result,
        CancellationToken ct,
        PreparedTask? prepared,
        string? pureOutputJson)
    {
        if (!auth.IsBoundTo(scope))
        {
            return Denied();
        }

        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (result.Status == "completed" && auth.RequiresStepReleasePolicyLock)
        {
            await DeclarativeTaskStore.LockProjectAsync(c, tx, scope.Project, false, ct);
        }

        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.State is not ("accepted" or "running") ||
            !await auth.CheckDbAsync(c, tx, scope, ct))
        {
            return Denied();
        }

        var row = await DynamicStepRows.ReadAsync(c, tx, scope, scope.StepKey, ct);
        if (prepared is not null && !MatchesPreparedAttempt(prepared, scope, row))
        {
            return Denied();
        }

        if (row?.Result is { } prior)
        {
            return prior == result ? Result<StepResult>.Success(prior) : Denied();
        }

        if (row is null || row.Attempt != scope.AttemptNo)
        {
            return Denied();
        }

        var pin = await catalog.ReadForRunAsync(c, tx, scope, current.Digest, ct);
        if (!pin.IsSuccess || pin.Value.Manifest.Plan is not { } plan)
        {
            return Denied();
        }

        var node = DynamicExecution.Node(plan, scope.StepKey);
        var pureCompletion = result.Status == "completed" && auth.RequiresPureTaskGrant;
        if (node is null || !node.IsExecutable && node.Type != "switch" ||
            !MatchesPlan(node, result, prepared) || pureCompletion != (pureOutputJson is not null))
        {
            return Denied();
        }

        var fork = ParallelReadiness.ForkForMember(plan, node.Id);
        if (current.Cursor != (fork?.Next ?? node.Id) ||
            !await ParallelReadiness.MatchesInputAsync(c, tx, scope, fork, row.Input, ct))
        {
            return Denied();
        }

        return await ReleaseAsync(
            c,
            tx,
            scope,
            result,
            plan,
            node,
            row,
            current.StartJson,
            fork?.Next,
            prepared?.Pin.Capability,
            pureOutputJson,
            ct);
    }

    private async Task<Result<StepResult>> ReleaseAsync(
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        StepResult result,
        CompiledWorkflowPlan plan,
        CompiledNode node,
        StepRow row,
        string startJson,
        string? memberJoin,
        CapabilityDefinition? preparedCapability,
        string? pureOutputJson,
        CancellationToken ct)
    {
        var checkedResult = await StepReleasePolicy.CheckAsync(
            c,
            tx,
            scope,
            node,
            result,
            preparedCapability,
            ct);
        if (checkedResult is null)
        {
            return Denied();
        }

        result = checkedResult;
        string? next = null;
        if (result.Status == "completed" && pureOutputJson is not null)
        {
            if (preparedCapability is null)
            {
                return Denied();
            }

            var saved = await StepOutputVerifier.StorePureAsync(
                crypto,
                c,
                tx,
                scope,
                result,
                preparedCapability,
                pureOutputJson,
                ct);
            if (saved.IsSuccess)
            {
                next = node.Next;
            }
            else if (saved.Error!.Code == "artifact_id_conflict")
            {
                result = new("failed", null, null, saved.Error.Code);
            }
            else
            {
                return Denied();
            }
        }
        else if (result.Status == "completed")
        {
            next = await StepOutputVerifier.VerifyAsync(
                crypto,
                c,
                tx,
                scope,
                plan,
                node,
                row.Input,
                result,
                preparedCapability,
                ct);
            if (next is null)
            {
                return Denied();
            }
        }
        else if (result.Status is not ("failed" or "needs_reconciliation") ||
                 result.Output is not null || result.Route is not null || result.ErrorCode is not { Length: > 0 and <= 128 })
        {
            return Denied();
        }

        // The join observes all sibling results, including failures and unsettled claims.
        if (!await RecordResultAsync(c, tx, scope, result, ct))
        {
            return Denied();
        }

        await RunGraphProgress.AdvanceAsync(c, tx, scope, plan, startJson, result, memberJoin ?? next, ct);
        await tx.CommitAsync(ct);
        return Result<StepResult>.Success(result);
    }

    private static async Task<bool> RecordResultAsync(
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        StepResult result,
        CancellationToken ct)
    {
        await using var command = Db.Command(c, tx, scope, """
            UPDATE execution.step_executions SET state=@state,result_json=@result,finished_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node AND attempt=@attempt
                AND state='running'
            """,
            ("state", result.Status),
            ("result", PublishedCatalog.Encode(result)),
            ("node", scope.StepKey),
            ("attempt", scope.AttemptNo));
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    private static bool MatchesPreparedAttempt(PreparedTask prepared, ExecutionScope scope, StepRow? row) =>
        row is not null && prepared.Request.Scope == scope && row.Attempt == scope.AttemptNo &&
        row.InvocationId == scope.InvocationId && row.Input == prepared.Request.Input &&
        row.CapabilityVersionId == prepared.Pin.VersionId;

    private static bool MatchesPlan(CompiledNode node, StepResult result, PreparedTask? prepared) =>
        prepared is null
            ? result.Status != "completed" || node.Type != "task"
            : node.Type == "task" && node.TaskKind == prepared.Pin.Kind &&
              node.CapabilityVersionId == prepared.Pin.VersionId && node.CapabilityDigest == prepared.Pin.Digest;

    private static Result<StepResult> Denied() =>
        RuntimeErrors.Fail<StepResult>("node_completion_denied", ErrorKind.Forbidden);
}
