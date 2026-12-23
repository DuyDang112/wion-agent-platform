using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetOrgBudgetHandler : IHandler
{
    Task<Result<ProjectBudgetSummary>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class GetOrgBudgetHandler(GovernanceDbContext context) : IGetOrgBudgetHandler
{
    public Task<Result<ProjectBudgetSummary>> HandleAsync(
        CancellationToken cancellationToken) =>
        context.ReadLifetimeAsync(cancellationToken);
}
