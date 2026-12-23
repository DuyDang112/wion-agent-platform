using WionAgent.ControlPlane.Host.Http;
using WionAgent.ControlPlane.Host.Security;
using WionAgent.ControlPlane.Definitions.Features;
using WionAgent.ControlPlane.Deployment.Features;
using WionAgent.ControlPlane.Governance.Features;
using WionAgent.ControlPlane.Resources.Features;

namespace WionAgent.ControlPlane.Host.Hosting;

internal static class ControlPlaneEndpoints
{
    internal static void MapControlPlaneEndpoints(this WebApplication app)
    {
        OperationalEndpoints.Map(app);

        var api = app.MapGroup("/v1").RequireAuthorization();
        api.MapDirectoryGovernance();
        api.MapOrganizationResources();

        var platform = api.MapGroup("").AddEndpointFilter(ControlPlaneEndpointFilters.RequirePlatformAdmin);
        platform.MapPlatformResources();
        platform.MapPlatformGovernance();

        var project = api.MapGroup("/organizations/{org:guid}/projects/{project:guid}")
            .AddEndpointFilter(ControlPlaneEndpointFilters.RequireActiveProjectAsync);
        project.MapProjectDefinitions();
        project.MapProjectResources();
        project.MapProjectGovernance();
        project.MapProjectDeployment();
    }
}
