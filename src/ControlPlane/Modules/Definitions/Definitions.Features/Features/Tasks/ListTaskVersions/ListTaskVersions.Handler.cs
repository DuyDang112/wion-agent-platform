using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IListTaskVersionsHandler : IHandler
{
    Task<Result<TaskVersionInfo[]>> HandleAsync(
        TaskVersionPage request,
        CancellationToken cancellationToken);
}

internal sealed class ListTaskVersionsHandler(ControlReadDbContext context) : IListTaskVersionsHandler
{
    public Task<Result<TaskVersionInfo[]>> HandleAsync(
        TaskVersionPage request,
        CancellationToken cancellationToken) =>
        context.ListTaskVersionsAsync(Guid.Empty, request.Limit, request.Offset, cancellationToken);
}
