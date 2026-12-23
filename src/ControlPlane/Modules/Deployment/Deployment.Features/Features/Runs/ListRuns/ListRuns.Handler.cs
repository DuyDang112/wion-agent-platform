using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Deployment.Features;

internal interface IListRunsHandler : IHandler, IQueryHandler<ListRunsRequest, RunSummary[]>
{
}

internal sealed class ListRunsHandler(ControlReadDbContext context) : IListRunsHandler
{
    public async Task<Result<RunSummary[]>> HandleAsync(
        ListRunsRequest request,
        CancellationToken cancellationToken)
    {
        var runs = context.Scoped<RunRow>().AsNoTracking();
        if (request.Status is { } status)
        {
            runs = runs.Where(run => run.Status == status);
        }

        if (request.DeploymentId is { } deploymentId)
        {
            runs = runs.Where(run => run.DeploymentId == deploymentId);
        }

        var rows = await runs
            .OrderByDescending(run => run.CreatedAt)
            .ThenBy(run => run.RunId)
            .Skip(request.Offset)
            .Take(request.Limit)
            .Select(run => new RunSummary(
                run.RunId,
                run.DeploymentId,
                run.Status,
                run.BudgetLimit,
                run.ReservedUsd,
                run.SpentUsd,
                run.Revision,
                run.CreatedAt))
            .ToArrayAsync(cancellationToken);

        return Result<RunSummary[]>.Success(rows);
    }
}
