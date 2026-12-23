using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListEffectiveModelsHandler : IHandler
{
    Task<Result<ProjectModel[]>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class ListEffectiveModelsHandler(ResourcesDbContext context) : IListEffectiveModelsHandler
{
    public async Task<Result<ProjectModel[]>> HandleAsync(CancellationToken cancellationToken)
    {
        var settings = await context.Set<ProjectSettingsRow>()
            .AsNoTracking()
            .Select(row => new ModelProviderSettings(
                row.DefaultProvider, row.AllowMock, row.AllowOpenai, row.AllowAnthropic, row.AllowLocal))
            .SingleOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            return Result<ProjectModel[]>.Failure(ResourceErrors.Missing);
        }

        var mock = BuiltInModelCatalog.MockVersionId;
        var openAi = BuiltInModelCatalog.OpenAiVersionId;
        var query =
            from model in context.Set<PlatformModelCatalogRow>().AsNoTracking()
            join project in context.Set<ProjectModelAccessRow>().AsNoTracking()
                on model.ModelVersion equals project.ModelVersion into projectGrants
            from project in projectGrants.DefaultIfEmpty()
            join organization in context.Set<OrganizationModelAccessRow>().AsNoTracking()
                on model.ModelVersion equals organization.ModelVersion into organizationGrants
            from organization in organizationGrants.DefaultIfEmpty()
            where project != null || model.ModelVersion == mock || model.ModelVersion == openAi
            orderby model.ModelVersion == mock ? 0 : model.ModelVersion == openAi ? 1 : 2, model.ModelVersion
            let jsonb = PostgresJsonText.ToJsonb(model.ModelJson)
            select new
            {
                model.ModelVersion,
                model.PriceVersion,
                Provider = PostgresJsonText.ReadProperty(jsonb, "Provider")!,
                Model = PostgresJsonText.ReadProperty(jsonb, "Model")!,
                Enabled = model.Enabled && project != null && project.Enabled &&
                    organization != null && organization.Enabled
            };

        var rows = await query.Take(100).ToArrayAsync(cancellationToken);
        var models = rows.Select(row => new ProjectModel(
            row.Provider,
            row.Model,
            row.ModelVersion,
            row.PriceVersion,
            row.Enabled && settings.Allows(row.Provider),
            settings.DefaultProvider == row.Provider && row.ModelVersion == (row.Provider == "mock" ? mock : openAi)))
            .ToArray();

        return Result<ProjectModel[]>.Success(models);
    }
}
