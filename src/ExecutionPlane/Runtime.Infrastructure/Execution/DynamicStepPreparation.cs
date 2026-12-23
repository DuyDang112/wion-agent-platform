using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Core;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>
/// Verifies graph progress, input lineage, and the pinned capability before recording a running attempt.
/// </summary>
public sealed class DynamicStepPreparation(
    NpgsqlDataSource db,
    ArtifactCrypto crypto,
    PublishedCatalog catalog,
    RunActivityAuthorizer auth) : IStepPreparation
{
    public async Task<Result<PreparedStep>> PrepareAsync(
        DynamicNodeRequest request,
        ExecutionScope scope,
        CancellationToken ct)
    {
        if (!auth.IsBoundTo(scope))
        {
            return Denied();
        }

        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (auth.RequiresPureTaskGrant)
        {
            await DeclarativeTaskStore.LockProjectAsync(c, tx, scope.Project, false, ct);
        }

        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.State is not ("accepted" or "running") ||
            current.StartJson != PublishedCatalog.Encode(request.Start) || request.NodeId != scope.StepKey ||
            !await auth.CheckDbAsync(c, tx, scope, ct))
        {
            return Denied();
        }

        var pin = await catalog.ReadForRunAsync(c, tx, scope, current.Digest, ct);
        var node = pin.IsSuccess
            ? DynamicExecution.Node(pin.Value.Manifest.Plan, scope.StepKey) : null;
        if (node is null || !node.IsExecutable && node.Type != "switch")
        {
            return Denied();
        }

        // The scoped capability read verifies the content pin and the canonical kind against the plan.
        var cap = node.IsExecutable ? await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct) : null;
        if (node.IsExecutable && cap is null)
        {
            return Denied();
        }

        var plan = pin.Value.Manifest.Plan!;
        var fork = ParallelReadiness.ForkForMember(plan, node.Id);
        var existing = await DynamicStepRows.ReadAsync(c, tx, scope, node.Id, ct);
        if (existing?.Result is { } prior)
        {
            return await ParallelReadiness.MatchesInputAsync(c, tx, scope, fork, existing.Input, ct)
                ? Result<PreparedStep>.Success(new(node, existing.Input, prior))
                : Denied();
        }

        if (current.Cursor != (fork?.Next ?? node.Id))
        {
            return Denied();
        }

        var input = await DynamicStepRows.ResolveInputAsync(c, tx, scope, request.Start, node.InputFrom, ct);
        if (input is null || !await ParallelReadiness.MatchesInputAsync(c, tx, scope, fork, input, ct))
        {
            return Denied();
        }

        return await PrepareAttemptAsync(c, tx, scope, node, cap, input, ct);
    }

    private async Task<Result<PreparedStep>> PrepareAttemptAsync(
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        CompiledNode node,
        CapabilityDefinition? cap,
        ArtifactReference input,
        CancellationToken ct)
    {
        var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, input.ArtifactId, ct);
        if (stored is null || stored.Value.Reference != input ||
            cap is not null && !BoundedObjectSchema.Validate(stored.Value.Json, cap.InputSchema))
        {
            return RuntimeErrors.Fail<PreparedStep>("node_input_invalid");
        }

        var task = await PrepareTaskAsync(c, tx, scope, node, cap, stored.Value, ct);
        // A denied grant still needs a running row so the journal can record the failed step.
        if (!await RecordAttemptAsync(c, tx, scope, node, input, ct))
        {
            return Denied();
        }

        await tx.CommitAsync(ct);
        return Result<PreparedStep>.Success(new(node, input, null, task));
    }

    private async Task<Result<PreparedTask>?> PrepareTaskAsync(
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        CompiledNode node,
        CapabilityDefinition? capability,
        PostgresJsonArtifacts.ArtifactRow input,
        CancellationToken ct)
    {
        if (node is not
            {
                Type: "task", TaskKind: { } kind,
                CapabilityVersionId: { } version, CapabilityDigest: { } digest
            } || capability is null)
        {
            return null;
        }

        if (auth.RequiresPureTaskGrant && !await DeclarativeTaskStore.AllowsAsync(c, tx, scope.Project, version, capability, ct))
        {
            return RuntimeErrors.Fail<PreparedTask>("task_pin_denied", ErrorKind.Forbidden);
        }

        var pin = new PinnedTaskDefinition(version, digest, kind, capability, input.Reference);
        return Result<PreparedTask>.Success(new(scope, pin, input.Json));
    }

    private static async Task<bool> RecordAttemptAsync(
        NpgsqlConnection c,
        NpgsqlTransaction tx,
        ExecutionScope scope,
        CompiledNode node,
        ArtifactReference input,
        CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, """
            INSERT INTO execution.step_executions(org,project,run_id,node_id,invocation_id,attempt,capability_version,input_ref,state)
            VALUES(@org,@project,@run,@node,@invocation,@attempt,NULLIF(@capability,'')::uuid,@input,'running')
            ON CONFLICT(org,project,run_id,node_id) DO UPDATE SET attempt=EXCLUDED.attempt
            WHERE step_executions.state='running' AND step_executions.invocation_id=EXCLUDED.invocation_id
                AND step_executions.input_ref=EXCLUDED.input_ref AND step_executions.attempt<=EXCLUDED.attempt
                AND step_executions.capability_version IS NOT DISTINCT FROM EXCLUDED.capability_version
            """,
            ("node", node.Id),
            ("invocation", scope.InvocationId),
            ("attempt", scope.AttemptNo),
            ("capability", node.CapabilityVersionId?.ToString() ?? ""),
            ("input", PublishedCatalog.Encode(input)));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    private static Result<PreparedStep> Denied() =>
        RuntimeErrors.Fail<PreparedStep>("node_admission_denied", ErrorKind.Forbidden);
}
