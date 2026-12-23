using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

public static class DeploymentInfrastructureRegistration
{
    public static IServiceCollection AddDeploymentInfrastructure(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> source)
    {
        services.TryAddScoped(provider => new PublicationDatabase(
            source(provider), provider.GetRequiredService<ProjectScope>()));
        services.TryAddScoped(provider => new WorkflowPublication(
            provider.GetRequiredService<PublicationDatabase>(),
            provider.GetRequiredService<IDefinitionSnapshotReader>(),
            provider.GetRequiredService<WorkflowAuthoringCompiler>()));
        services.TryAddScoped<WorkflowAuthoringCompiler>();
        services.TryAddScoped<TaskPublisher>();
        services.TryAddScoped<IDraftDefinitionChecks, DraftDefinitionChecks>();
        services.TryAddScoped<DeploymentRevocation>();
        return services;
    }
}
