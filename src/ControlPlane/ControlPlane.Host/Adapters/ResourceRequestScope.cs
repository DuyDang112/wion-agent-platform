using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.ControlPlane.Host.Security;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.ControlPlane.Host.Adapters;

internal static class ResourceRequestScope
{
    internal static ProjectScope ResolveScope(IServiceProvider provider)
    {
        if (provider.GetRequiredService<ProjectScopeSelection>().Scope is { } project)
        {
            return project;
        }

        var http = provider.GetRequiredService<IHttpContextAccessor>().HttpContext;
        if (http is null || http.Request.RouteValues.ContainsKey("project"))
        {
            throw new InvalidOperationException("Verified resource scope is required.");
        }

        if (http.Items.TryGetValue(ProjectAccessMiddleware.AccessKey, out var access) &&
            access is ProjectAccess { OrgRole: "admin" } &&
            Guid.TryParse(http.Request.RouteValues["org"]?.ToString(), out var organization) &&
            organization != Guid.Empty)
        {
            return new ProjectScope(organization, Guid.Empty);
        }

        if (!http.Request.RouteValues.ContainsKey("org") &&
            http.Request.Path.StartsWithSegments("/v1/platform"))
        {
            return new ProjectScope(Guid.Empty, Guid.Empty);
        }

        throw new InvalidOperationException("Verified resource scope is required.");
    }
}
