using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>
/// Loads the immutable plan for an exact admitted start under a live activity lease.
/// </summary>
public sealed class DynamicPlanReader
{
    private readonly NpgsqlDataSource _db;
    private readonly IBoundPublishedExecutionReader _published;

    public DynamicPlanReader(
        NpgsqlDataSource db,
        PublishedCatalog catalog,
        RunActivityAuthorizer auth) : this(db, new BoundPublishedExecutionReader(catalog, auth))
    {
    }

    internal DynamicPlanReader(
        NpgsqlDataSource db,
        IBoundPublishedExecutionReader published)
    {
        _db = db;
        _published = published;
    }

    public async Task<Result<CompiledWorkflowPlan>> LoadAsync(
        WorkflowStart start,
        ExecutionScope scope,
        CancellationToken ct)
    {
        await using var connection = await Db.OpenAsync(_db, scope.Project, ct);
        var pin = await _published.ReadForRunAsync(connection, scope, ct);
        if (pin.Error?.Code == IBoundPublishedExecutionReader.AuthorityDenied)
        {
            return RuntimeErrors.Fail<CompiledWorkflowPlan>("plan_authority_denied", ErrorKind.Forbidden);
        }

        if (!pin.IsSuccess || pin.Value.Manifest.Plan is not { } plan)
        {
            return RuntimeErrors.Fail<CompiledWorkflowPlan>("plan_not_found", ErrorKind.NotFound);
        }

        await using var command = Db.Command(
            connection,
            null,
            scope,
            """
            SELECT start_json FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
                AND deployment_id=@deployment AND manifest_digest=@digest
            """,
            ("deployment", scope.DeploymentId),
            ("digest", pin.Value.Digest));
        if ((string?)await command.ExecuteScalarAsync(ct) != PublishedCatalog.Encode(start))
        {
            return RuntimeErrors.Fail<CompiledWorkflowPlan>("plan_admission_mismatch", ErrorKind.Forbidden);
        }

        return Result<CompiledWorkflowPlan>.Success(plan);
    }
}
