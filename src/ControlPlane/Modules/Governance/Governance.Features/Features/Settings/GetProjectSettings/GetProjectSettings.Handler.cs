using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetProjectSettingsHandler : IHandler
{
    Task<Result<ProjectSettings>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class GetProjectSettingsHandler(GovernanceDbContext context) : IGetProjectSettingsHandler
{
    public async Task<Result<ProjectSettings>> HandleAsync(CancellationToken cancellationToken)
    {
        var settings = await context.Set<ProjectSettingsRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return settings is null
            ? Result<ProjectSettings>.Failure(GovernanceErrors.Missing)
            : Result<ProjectSettings>.Success(settings.ToResponse());
    }
}
