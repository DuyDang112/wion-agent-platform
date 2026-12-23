using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetProjectBudgetHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        BudgetLimitRequest request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetProjectBudgetHandler(GovernanceDbContext context) : ISetProjectBudgetHandler
{
    public Task<Result<Unit>> HandleAsync(
        BudgetLimitRequest request,
        string actor,
        CancellationToken cancellationToken) =>
        context.ChangeLifetimeAsync(request, actor, cancellationToken);
}
