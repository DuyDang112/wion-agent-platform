using System.Security.Claims;
using Npgsql;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api.Security;

internal sealed record ProjectAccess(string? OrgRole, string? ProjectRole, string[]? CustomPermissions = null)
{
    internal static readonly object Key = new();
    internal string[] Permissions => CustomPermissions ?? [];
    internal bool Visible => OrgRole is not null || ProjectRole is not null || Permissions.Length > 0;
}

internal sealed class ProjectAccessMiddleware(RequestDelegate next, IConfiguration config)
{
    public async Task InvokeAsync(HttpContext http, ControlConnectionPool pool, ProjectScopeSelection selection)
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
        bool service = http.User.Identity.AuthenticationType == ServiceAccountAuthentication.SchemeName;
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
            var grant = service
                ? new ProjectAccess(null, null, http.User.FindAll("wion_permission").Select(c => c.Value).ToArray())
                : await ResolveAsync(pool, org, project, actor, http.RequestAborted);
            http.Items[ProjectAccess.Key] = grant;
            if (project != Guid.Empty)
            {
                if (grant.OrgRole != "admin" && grant.ProjectRole is null && grant.Permissions.Length == 0)
                {
                    http.Response.StatusCode = 403;
                    return;
                }
                selection.Bind(new(org, project));
            }
        }
        else if (config.GetValue<bool>("WION_LEGACY_PROJECT_ROUTES") && config["WION_AUTH_MODE"] == "local"
                 && http.Request.Path.StartsWithSegments("/v1") &&
                 !http.Request.Path.StartsWithSegments("/v1/organizations") &&
                 actor.StartsWith("local:", StringComparison.Ordinal) && actor != "local:platform-admin")
        {
            http.Items[ProjectAccess.Key] = new ProjectAccess(null, actor[6..]);
            selection.Bind(ExecutionEnvironment.Load("operator").Scope);
        }
        await next(http);
    }

    private static async Task<ProjectAccess> ResolveAsync(ControlConnectionPool pool, Guid org, Guid project, string actor, CancellationToken ct)
    {
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT COALESCE((SELECT role FROM control.org_members WHERE org=@org AND subject=@actor),
                       CASE WHEN EXISTS(SELECT 1 FROM control.project_members WHERE org=@org AND subject=@actor) OR control.has_custom_membership(@org,@project,@actor)
                       THEN 'member' END),
                   (SELECT role FROM control.project_members WHERE org=@org AND project=@project AND subject=@actor),
                   (SELECT r.permissions FROM control.role_bindings b JOIN control.project_roles r
                    ON r.org=b.org AND r.project=b.project AND r.id=b.role_id
                    WHERE b.org=@org AND b.project=@project AND b.subject=@actor)
            """, c);
        cmd.Parameters.AddWithValue("org", org);
        cmd.Parameters.AddWithValue("project", project);
        cmd.Parameters.AddWithValue("actor", actor);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new(r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? [] : r.GetFieldValue<string[]>(2));
    }
}
