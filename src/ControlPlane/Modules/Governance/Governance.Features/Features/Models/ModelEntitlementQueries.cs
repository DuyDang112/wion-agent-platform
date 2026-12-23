using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class ModelEntitlementQueries
{
    internal static async Task<Result<ModelEntitlement[]>> ListModelEntitlementsAsync(
        this GovernanceDbContext context,
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<ModelEntitlement[]>.Failure(GovernanceErrors.Invalid);
        }

        var models = context.Set<PlatformModelCatalogRow>().AsNoTracking();
        var organization = context.Set<OrganizationModelAccessRow>().AsNoTracking();
        var project = context.Set<ProjectModelAccessRow>().AsNoTracking();
        var scoped = context.Scope.ProjectId != Guid.Empty;
        var query = scoped
            ? from grant in organization
              join model in models on grant.ModelVersion equals model.ModelVersion
              join projectGrant in project on grant.ModelVersion equals projectGrant.ModelVersion into projects
              from projectGrant in projects.DefaultIfEmpty()
              where context.Set<ProjectsRow>().Any(row => row.Active)
              orderby model.ModelVersion
              select new ModelEntitlementRow(
                  model.ModelVersion,
                  model.ModelJson,
                  model.PriceJson,
                  model.Enabled,
                  grant.Enabled,
                  projectGrant != null && projectGrant.Enabled,
                  projectGrant == null ? 0 : projectGrant.Revision)
            : from model in models
              join grant in organization on model.ModelVersion equals grant.ModelVersion into organizations
              from grant in organizations.DefaultIfEmpty()
              orderby model.ModelVersion
              select new ModelEntitlementRow(
                  model.ModelVersion,
                  model.ModelJson,
                  model.PriceJson,
                  model.Enabled,
                  grant != null && grant.Enabled,
                  grant != null && grant.Enabled,
                  grant == null ? 0 : grant.Revision);

        var rows = await query.Skip(offset ?? 0).Take(limit ?? 50).ToArrayAsync(cancellationToken);
        return Result<ModelEntitlement[]>.Success(rows.Select(ToResponse).ToArray());
    }

    private static ModelEntitlement ToResponse(ModelEntitlementRow row) =>
        new(
            row.Id,
            JsonSerializer.Deserialize<PublishedModelSpec>(row.ModelJson)!,
            JsonSerializer.Deserialize<ModelCostQuote>(row.PriceJson)!,
            row.Enabled,
            row.Revision,
            row.PlatformEnabled,
            row.OrganizationEnabled,
            row.Enabled && row.PlatformEnabled && row.OrganizationEnabled);

    private sealed record ModelEntitlementRow(
        Guid Id,
        string ModelJson,
        string PriceJson,
        bool PlatformEnabled,
        bool OrganizationEnabled,
        bool Enabled,
        long Revision);
}
