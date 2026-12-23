using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListProviderCredentialMetadataHandler : IHandler
{
    Task<Result<OrganizationProviderInfo[]>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class ListProviderCredentialMetadataHandler(ResourcesDbContext context)
    : IListProviderCredentialMetadataHandler
{
    public async Task<Result<OrganizationProviderInfo[]>> HandleAsync(CancellationToken cancellationToken)
    {
        var rows = await context.Set<OrganizationModelProvidersRow>()
            .AsNoTracking()
            .OrderBy(row => row.Provider)
            .Select(row => new OrganizationProviderInfo(row.Provider, row.Revision, row.Enabled, row.Encrypted != null))
            .ToArrayAsync(cancellationToken);

        return Result<OrganizationProviderInfo[]>.Success(rows);
    }
}
