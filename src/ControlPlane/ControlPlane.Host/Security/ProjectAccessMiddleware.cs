using System.Security.Claims;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.ControlPlane.Host.Security;

internal sealed class ProjectAccessMiddleware(RequestDelegate next)
{
    internal static readonly object AccessKey = new();

    public async Task InvokeAsync(
        HttpContext http,
        ProjectAccessReader access,
        ProjectScopeSelection selection)
    {
        if (http.User.Identity?.IsAuthenticated != true)
        {
            await next(http);
            return;
        }

        if (http.User.FindFirstValue("sub") is not { Length: > 0 and <= 256 } actor)
        {
            http.Response.StatusCode = 403;
            return;
        }

        var service = http.User.Identity.AuthenticationType == ServiceAccountAuthentication.SchemeName;
        if (!service && actor.StartsWith("service:", StringComparison.Ordinal))
        {
            http.Response.StatusCode = 403;
            return;
        }

        if (Guid.TryParse(http.Request.RouteValues["org"]?.ToString(), out var org))
        {
            var project = Guid.TryParse(http.Request.RouteValues["project"]?.ToString(), out var id) ? id : Guid.Empty;
            if (org == Guid.Empty || (http.Request.RouteValues.ContainsKey("project") && project == Guid.Empty))
            {
                http.Response.StatusCode = 403;
                return;
            }

            var scope = new ProjectScope(org, project);
            var grant = service
                ? new ProjectAccess(null, null, http.User.FindAll("wion_permission").Select(c => c.Value).ToArray())
                : await access.ResolveAsync(scope, actor, http.RequestAborted);
            http.Items[AccessKey] = grant;

            if (project != Guid.Empty)
            {
                if (grant.OrgRole != "admin" && grant.ProjectRole is null && grant.Permissions.Length == 0)
                {
                    http.Response.StatusCode = 403;
                    return;
                }

                selection.Bind(scope);
            }
        }

        await next(http);
    }
}
