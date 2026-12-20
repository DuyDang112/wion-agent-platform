using WionAgent.ControlPlane.Api.Security;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

internal static class GovernanceEndpoints
{
    internal static void Map(RouteGroupBuilder project)
    {
        project.MapGet("/operations", async (ProjectOperationsReader reader, CancellationToken ct) =>
            Results.Ok(await reader.ReadAsync(ct))).RequireAuthorization(Access.Operate).WithTags("Operations").Produces<ProjectOperationsSnapshot>();
        var admin = project.MapGroup("/governance").RequireAuthorization("project-admin").WithTags("Governance");
        admin.MapGet("/roles", (int? offset, int? limit, ProjectRoles svc, CancellationToken ct) => svc.ListAsync(offset, limit, ct)).Produces<ProjectRole[]>();
        admin.MapPut("/roles/{id:guid}", (Guid id, SetProjectRole request, ProjectRoles svc, HttpContext http, CancellationToken ct) =>
            svc.SetAsync(id, request, Access.Actor(http.User), ct)).Produces<ProjectRole>().ProducesProblem(409).ProducesProblem(422);
        admin.MapGet("/role-bindings", (int? offset, int? limit, ProjectRoles svc, CancellationToken ct) =>
            svc.ListBindingsAsync(offset, limit, ct)).Produces<RoleBinding[]>();
        admin.MapPut("/role-bindings", (RoleBinding request, ProjectRoles svc, HttpContext http, CancellationToken ct) =>
            svc.BindAsync(request, Access.Actor(http.User), ct)).Produces(204).ProducesProblem(404);
        admin.MapGet("/service-accounts", (int? offset, int? limit, ServiceAccounts svc, CancellationToken ct) => svc.ListAsync(offset, limit, ct)).Produces<ServiceAccountInfo[]>();
        admin.MapPost("/service-accounts", (CreateServiceAccount request, ServiceAccounts svc, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return svc.CreateAsync(request, Access.Actor(http.User), ct);
        }).Produces<IssuedServiceAccount>().ProducesProblem(409);
        admin.MapPost("/service-accounts/{id:guid}/rotate", (Guid id, RotateServiceAccount request, ServiceAccounts svc, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return svc.ChangeAsync(id, request, false, Access.Actor(http.User), ct);
        }).Produces<IssuedServiceAccount>().ProducesProblem(409);
        admin.MapPost("/service-accounts/{id:guid}/revoke", (Guid id, RotateServiceAccount request, ServiceAccounts svc, HttpContext http, CancellationToken ct) =>
            svc.ChangeAsync(id, request, true, Access.Actor(http.User), ct)).Produces<ServiceAccountInfo>().ProducesProblem(409);
        admin.MapGet("/credentials/openai", () => ApiResults.Error("organization_credentials_required", 410));
        admin.MapPut("/credentials/openai", () => ApiResults.Error("organization_credentials_required", 410));
        var budgets = project.MapGroup("/finops/monthly").WithTags("FinOps");
        budgets.MapGet("/", (Guid org, Guid project, DateOnly? month, MonthlyBudgets svc, CancellationToken ct) =>
            svc.ReadAsync(org, project, month, ct)).RequireAuthorization(Access.Read).Produces<MonthlyBudgetSummary>();
        budgets.MapPut("/", (Guid org, Guid project, MonthlyBudgetLimit request, MonthlyBudgets svc, HttpContext http, CancellationToken ct) =>
            svc.SetAsync(org, project, request, Access.Actor(http.User), ct)).RequireAuthorization("project-admin").Produces(204).ProducesProblem(409);
    }
}
