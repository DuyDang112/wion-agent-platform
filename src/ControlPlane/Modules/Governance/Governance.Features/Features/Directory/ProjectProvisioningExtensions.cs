using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class ProjectProvisioningExtensions
{
    internal static Task<Result<Unit>> StageProjectDirectoryAsync(
        this GovernanceDbContext context,
        CreateProject request,
        CancellationToken cancellationToken)
    {
        context.Add(new ProjectDirectoryRow
        {
            Org = context.Scope.OrganizationId,
            Project = context.Scope.ProjectId,
            Name = request.Name
        });
        context.Add(new BudgetAccountsRow
        {
            Org = context.Scope.OrganizationId,
            Account = context.Scope.ProjectId,
            Kind = "project",
            LimitUsd = request.BudgetUsd
        });
        return context.SaveAsync(cancellationToken);
    }

    internal static async Task ApplyProvisionedSettingsAsync(
        this GovernanceDbContext context,
        CancellationToken cancellationToken)
    {
        var settings = await context.Set<ProjectSettingsRow>().SingleAsync(cancellationToken);
        settings.AllowOpenai = false;
        settings.AllowMutations = false;
        settings.MaxRunBudgetUsd = 1;
        settings.MaxActiveRuns = 32;
    }
}
