using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IListVersionsForTaskHandler : IHandler
{
    Task<Result<TaskVersionInfo[]>> HandleAsync(
        Guid id,
        TaskVersionPage request,
        CancellationToken cancellationToken);
}

internal sealed class ListVersionsForTaskHandler(ControlReadDbContext context) : IListVersionsForTaskHandler
{
    public Task<Result<TaskVersionInfo[]>> HandleAsync(
        Guid id,
        TaskVersionPage request,
        CancellationToken cancellationToken) =>
        context.ListTaskVersionsAsync(id, request.Limit, request.Offset, cancellationToken);
}
