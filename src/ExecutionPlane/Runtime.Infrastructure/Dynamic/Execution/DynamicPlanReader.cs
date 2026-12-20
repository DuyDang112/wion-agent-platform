using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Load immutable plan only after the actual activity metadata is bound.</summary>
public sealed class DynamicPlanReader(NpgsqlDataSource db, PublishedCatalog catalog, RunActivityAuthorizer auth)
{
    public async Task<Result<CompiledWorkflowPlan>> LoadAsync(WorkflowStart start, ExecutionScope scope, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        if (!await auth.CheckDbAsync(c, null, scope, ct))
            return RuntimeErrors.Fail<CompiledWorkflowPlan>("plan_authority_denied", ErrorKind.Forbidden);
        var pin = await catalog.ReadAsync(c, null, scope.Project, scope.DeploymentId, ct);
        if (!pin.IsSuccess || pin.Value.Manifest.Plan is not { } plan)
            return RuntimeErrors.Fail<CompiledWorkflowPlan>("plan_not_found", ErrorKind.NotFound);
        await using var cmd = Db.Command(c, null, scope, """
            SELECT start_json FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
                AND deployment_id=@deployment AND manifest_digest=@digest
            """, ("deployment", scope.DeploymentId), ("digest", pin.Value.Digest));
        if ((string?)await cmd.ExecuteScalarAsync(ct) != PublishedCatalog.Encode(start))
            return RuntimeErrors.Fail<CompiledWorkflowPlan>("plan_admission_mismatch", ErrorKind.Forbidden);
        return Result<CompiledWorkflowPlan>.Success(plan);
    }
}
