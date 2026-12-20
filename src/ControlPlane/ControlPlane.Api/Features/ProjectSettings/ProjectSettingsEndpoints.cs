using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

internal static class ProjectSettingsEndpoints
{
    internal static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/", (Guid org, Guid project, DirectoryQueries q, CancellationToken ct) => q.ReadAsync(org, project, ct))
            .RequireAuthorization(Access.Read).WithTags("Projects").Produces<DirectoryEntry>();
        g.MapPut("/", (Guid org, Guid project, RenameDirectoryEntry request, HttpContext http, OrganizationService service, CancellationToken ct) =>
            service.RenameAsync(org, project, request, Access.Actor(http.User), ct)).RequireAuthorization("project-admin").WithTags("Projects");
        g.MapGet("/settings", (Guid org, Guid project, ProjectSettingsService service, CancellationToken ct) => service.GetAsync(org, project, ct))
            .RequireAuthorization(Access.Read).WithTags("Project Settings").Produces<ProjectSettings>();
        g.MapPut("/settings", (Guid org, Guid project, ProjectSettings request, HttpContext http, ProjectSettingsService service, CancellationToken ct) =>
            service.SetAsync(org, project, request, Access.Actor(http.User), ct)).RequireAuthorization("project-admin").WithTags("Project Settings").Produces<ProjectSettings>();
        g.MapGet("/models", (Guid org, Guid project, ProjectSettingsService service, CancellationToken ct) => service.ModelsAsync(org, project, ct))
            .RequireAuthorization(Access.Read).WithTags("Models").Produces<ProjectModel[]>();
        g.MapPut("/finops/budget", (Guid org, Guid project, BudgetLimitRequest request, HttpContext http, ProjectSettingsService service, CancellationToken ct) =>
            service.SetBudgetAsync(org, project, request, Access.Actor(http.User), ct)).RequireAuthorization("project-admin").WithTags("FinOps");
        g.MapGet("/members", (Guid org, Guid project, int? offset, int? limit, MembershipService service, CancellationToken ct) =>
            service.ListAsync(org, project, offset, limit, ct)).RequireAuthorization("project-admin").WithTags("Memberships").Produces<MembershipEntry[]>();
        g.MapPut("/members", (Guid org, Guid project, SetMembership request, HttpContext http, MembershipService service, CancellationToken ct) =>
            service.SetAsync(org, project, request, Access.Actor(http.User), ct)).RequireAuthorization("project-admin").WithTags("Memberships");
    }
}
