using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Host.Security;

internal static class ControlPlaneEndpointFilters
{
    internal static ValueTask<object?> RequirePlatformAdmin(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        return Access.IsPlatformAdmin(Access.Actor(http.User), config)
            ? next(context)
            : ValueTask.FromResult<object?>(ResultHttp.Problem(
                "platform_admin_required",
                StatusCodes.Status403Forbidden));
    }

    internal static async ValueTask<object?> RequireActiveProjectAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var projects = http.RequestServices.GetRequiredService<ProjectAccessReader>();
        var scope = http.RequestServices.GetRequiredService<ProjectScope>();
        if (!await projects.IsActiveAsync(scope, http.RequestAborted))
        {
            return ResultHttp.Problem("project_inactive", StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}
