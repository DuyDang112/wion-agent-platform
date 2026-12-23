using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Verifies join receipts and writes typed graph projections.</summary>
public sealed class GraphControlExecutor(
    NpgsqlDataSource db,
    ArtifactCrypto crypto,
    PublishedCatalog catalog,
    RunActivityAuthorizer auth)
{
    public async Task<StepResult> ExecuteAsync(DynamicNodeRequest request, ExecutionScope scope, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var context = await new ControlNodeReader(catalog, auth).ReadAsync(c, tx, request, scope, ct);
        if (context.Node.Type is not ("map" or "join"))
        {
            throw new DynamicExecutionRejectedException("graph_control_denied");
        }

        if (context.Existing?.Result is { } prior)
        {
            return prior;
        }

        await ControlStepWriter.OpenAsync(c, tx, scope, context.Input, ct);
        var result = await ExecuteGraphAsync(c, tx, scope, context, request.Start, ct);

        await ControlStepWriter.CompleteAsync(
            c,
            tx,
            scope,
            context,
            result,
            result.Status == "completed" ? context.Node.Next : null,
            ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task<StepResult> ExecuteGraphAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        ControlNodeContext context,
        WorkflowStart start,
        CancellationToken ct)
    {
        var join = context.Node.Type == "join"
            ? await ParallelJoin.ReadAsync(connection, transaction, scope, context, ct)
            : null;
        if (join?.Failure is { } failure)
        {
            return failure;
        }

        var output = await new ArtifactProjection(crypto).MapAsync(
            connection,
            transaction,
            scope,
            start,
            context.Node,
            join?.Outputs,
            ct);
        return new("completed", output, null, null);
    }
}
