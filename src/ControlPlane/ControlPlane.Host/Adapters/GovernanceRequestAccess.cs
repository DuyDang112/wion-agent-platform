using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Host.Security;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.ControlPlane.Host.Adapters;

internal sealed class GovernanceRequestAccess(IConfiguration configuration) : IGovernanceRequestAccess
{
    public bool IsPlatformAdmin(HttpContext http) => Access.IsPlatformAdmin(Access.Actor(http.User), configuration);

    public bool IsOrganizationVisible(HttpContext http) =>
        http.Items.TryGetValue(ProjectAccessMiddleware.AccessKey, out var grant) &&
        grant is ProjectAccess { Visible: true };

    public bool IsHuman(HttpContext http) =>
        http.User.Identity?.AuthenticationType != ServiceAccountAuthentication.SchemeName;

    internal static ProjectScope ResolveScope(IServiceProvider provider)
    {
        if (provider.GetRequiredService<ProjectScopeSelection>().Scope is { } project)
        {
            return project;
        }

        var http = provider.GetRequiredService<IHttpContextAccessor>().HttpContext;
        if (http is null || http.Request.RouteValues.ContainsKey("project"))
        {
            throw new InvalidOperationException("Verified governance scope is required.");
        }

        if (http.Items.ContainsKey(ProjectAccessMiddleware.AccessKey) &&
            Guid.TryParse(http.Request.RouteValues["org"]?.ToString(), out var organization) &&
            organization != Guid.Empty)
        {
            return new ProjectScope(organization, Guid.Empty);
        }

        if (!http.Request.RouteValues.ContainsKey("org"))
        {
            return new ProjectScope(Guid.Empty, Guid.Empty);
        }

        throw new InvalidOperationException("Verified governance scope is required.");
    }
}
