using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

internal static class OrganizationEndpoints
{
    internal static void Map(RouteGroupBuilder root)
    {
        var g = root.MapGroup("/organizations").WithTags("Organizations");
        g.MapPost("/", (CreateOrganization request, HttpContext http, IConfiguration config, OrganizationService service, CancellationToken ct) =>
        {
            var actor = Access.Actor(http.User);
            bool creator = Access.IsPlatformAdmin(actor, config);
            return creator ? service.CreateOrgAsync(request, actor, ct) : Task.FromResult(ApiResults.Error("platform_admin_required", 403));
        }).Produces(201);
        g.MapGet("/", (int? offset, int? limit, HttpContext http, DirectoryQueries q, CancellationToken ct) =>
            q.ListAsync(Guid.Empty, Access.Actor(http.User), offset, limit, ct)).Produces<DirectoryEntry[]>();
        g.MapGet("/{org:guid}", (Guid org, HttpContext http, DirectoryQueries q, CancellationToken ct) =>
            http.Items.TryGetValue(ProjectAccess.Key, out var value) && value is ProjectAccess { Visible: true }
                ? q.ReadAsync(org, Guid.Empty, ct) : Task.FromResult(ApiResults.Error("organization_access_denied", 403))).Produces<DirectoryEntry>();
        g.MapPut("/{org:guid}", (Guid org, RenameDirectoryEntry request, HttpContext http, OrganizationService service, CancellationToken ct) =>
            service.RenameAsync(org, Guid.Empty, request, Access.Actor(http.User), ct)).RequireAuthorization("org-admin").Produces(204);
        g.MapGet("/{org:guid}/projects", (Guid org, int? offset, int? limit, HttpContext http, DirectoryQueries q, CancellationToken ct) =>
            q.ListAsync(org, Access.Actor(http.User), offset, limit, ct)).Produces<DirectoryEntry[]>().WithTags("Projects");
        g.MapPost("/{org:guid}/projects", (Guid org, CreateProject request, HttpContext http, OrganizationService service, CancellationToken ct) =>
            service.CreateProjectAsync(org, request, Access.Actor(http.User), ct)).RequireAuthorization("org-admin").Produces(201).WithTags("Projects");
        g.MapGet("/{org:guid}/members", (Guid org, int? offset, int? limit, MembershipService service, CancellationToken ct) =>
            service.ListAsync(org, Guid.Empty, offset, limit, ct)).RequireAuthorization("org-admin").WithTags("Memberships");
        g.MapPut("/{org:guid}/members", (Guid org, SetMembership request, HttpContext http, MembershipService service, CancellationToken ct) =>
            service.SetAsync(org, Guid.Empty, request, Access.Actor(http.User), ct)).RequireAuthorization("org-admin").WithTags("Memberships");
        g.MapGet("/{org:guid}/audit", (Guid org, int? offset, int? limit, DirectoryQueries q, CancellationToken ct) =>
            q.AuditAsync(org, offset, limit, ct)).RequireAuthorization("org-admin").WithTags("Audit").Produces<AuditEntry[]>();
        g.MapGet("/{org:guid}/budget/monthly/projects", (Guid org, DateOnly? month, int? offset, int? limit, MonthlyBudgets svc, CancellationToken ct) =>
            svc.ListProjectCostsAsync(org, month, offset, limit, ct)).RequireAuthorization("org-admin").WithTags("FinOps").Produces<MonthlyProjectCost[]>();
        g.MapGet("/{org:guid}/budget/monthly", (Guid org, DateOnly? month, MonthlyBudgets svc, CancellationToken ct) =>
            svc.ReadAsync(org, Guid.Empty, month, ct)).RequireAuthorization("org-admin").WithTags("FinOps").Produces<MonthlyBudgetSummary>();
        g.MapPut("/{org:guid}/budget/monthly", (Guid org, MonthlyBudgetLimit request, MonthlyBudgets svc, HttpContext http, CancellationToken ct) =>
            svc.SetAsync(org, Guid.Empty, request, Access.Actor(http.User), ct)).RequireAuthorization("org-admin").WithTags("FinOps").Produces(204).ProducesProblem(409);
        g.MapGet("/{org:guid}/budget", (Guid org, ProjectSettingsService service, CancellationToken ct) =>
            service.GetBudgetAsync(org, Guid.Empty, ct)).RequireAuthorization("org-admin").WithTags("FinOps");
        g.MapPut("/{org:guid}/budget", (Guid org, BudgetLimitRequest request, HttpContext http, ProjectSettingsService service, CancellationToken ct) =>
            service.SetBudgetAsync(org, Guid.Empty, request, Access.Actor(http.User), ct)).RequireAuthorization("org-admin").WithTags("FinOps");
    }
}
