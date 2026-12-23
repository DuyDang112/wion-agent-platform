using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetProjectBudgetHandler : IHandler
{
    Task<Result<ProjectBudgetSummary>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class GetProjectBudgetHandler(GovernanceDbContext context) : IGetProjectBudgetHandler
{
    public Task<Result<ProjectBudgetSummary>> HandleAsync(
        CancellationToken cancellationToken) =>
        context.ReadLifetimeAsync(cancellationToken);
}
