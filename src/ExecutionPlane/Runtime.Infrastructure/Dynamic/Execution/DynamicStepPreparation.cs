using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

public sealed record PreparedStep(CompiledNode Node, CapabilityDefinition? Capability,
    ArtifactReference Input, StepResult? Existing);

/// <summary>DB cursor verifies actual graph progress; worker cannot skip steps or substitute input references.</summary>
public sealed class DynamicStepPreparation(
    NpgsqlDataSource db, ArtifactCrypto crypto, PublishedCatalog catalog, RunActivityAuthorizer auth)
{
    public async Task<Result<PreparedStep>> PrepareAsync(
        DynamicNodeRequest request, ExecutionScope scope, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.State is not ("accepted" or "running") ||
            current.StartJson != PublishedCatalog.Encode(request.Start) || request.NodeId != scope.StepKey ||
            !await auth.CheckDbAsync(c, tx, scope, ct)) return Denied();

        var pin = await catalog.ReadAsync(c, tx, scope.Project, scope.DeploymentId, ct);
        var node = pin.IsSuccess && current.Digest == pin.Value.Digest
            ? DynamicExecution.Node(pin.Value.Manifest.Plan, scope.StepKey) : null;
        if (node is null || !node.IsExecutable && node.Type != "switch") return Denied();
        var cap = node.IsExecutable ? await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct) : null;
        if (node.IsExecutable && cap is null) return Denied();

        var existing = await DynamicStepRows.ReadAsync(c, tx, scope, node.Id, ct);
        if (existing?.Result is { } prior)
            return Result<PreparedStep>.Success(new(node, cap, existing.Input, prior));
        if (!ParallelReadiness.Allows(pin.Value.Manifest.Plan!, node, current.Cursor)) return Denied();

        var input = await DynamicStepRows.ResolveInputAsync(c, tx, scope, request.Start, node.InputFrom, ct);
        if (input is null) return Denied();
        var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, input.ArtifactId, ct);
        if (stored is null || stored.Value.Reference != input ||
            cap is not null && !BoundedObjectSchema.Validate(stored.Value.Json, cap.InputSchema))
            return RuntimeErrors.Fail<PreparedStep>("node_input_invalid");

        await using var cmd = Db.Command(c, tx, scope, """
            INSERT INTO execution.step_executions(org,project,run_id,node_id,invocation_id,attempt,capability_version,input_ref,state)
            VALUES(@org,@project,@run,@node,@invocation,@attempt,NULLIF(@capability,'')::uuid,@input,'running')
            ON CONFLICT(org,project,run_id,node_id) DO UPDATE SET attempt=EXCLUDED.attempt
            WHERE step_executions.state='running' AND step_executions.invocation_id=EXCLUDED.invocation_id
                AND step_executions.input_ref=EXCLUDED.input_ref AND step_executions.attempt<=EXCLUDED.attempt
            """, ("node", node.Id), ("invocation", scope.InvocationId), ("attempt", scope.AttemptNo),
            ("capability", node.CapabilityVersionId?.ToString() ?? ""), ("input", PublishedCatalog.Encode(input)));
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return Denied();
        await tx.CommitAsync(ct);
        return Result<PreparedStep>.Success(new(node, cap, input, null));
    }

    private static Result<PreparedStep> Denied() =>
        RuntimeErrors.Fail<PreparedStep>("node_admission_denied", ErrorKind.Forbidden);
}
