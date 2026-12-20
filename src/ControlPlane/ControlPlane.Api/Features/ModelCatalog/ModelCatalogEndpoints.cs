using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

internal static class ModelCatalogEndpoints
{
    internal static void Map(RouteGroupBuilder root, RouteGroupBuilder project)
    {
        var catalog = root.MapGroup("/platform/model-versions").WithTags("Platform model catalog");
        catalog.AddEndpointFilter((ctx, next) =>
        {
            var actor = Access.Actor(ctx.HttpContext.User);
            var config = ctx.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            return Access.IsPlatformAdmin(actor, config) ? next(ctx) : ValueTask.FromResult<object?>(ApiResults.Error("platform_admin_required", 403));
        });
        catalog.MapGet("/", (int? offset, int? limit, PlatformModelCatalog svc, CancellationToken ct) =>
            svc.ListAsync(offset, limit, ct)).Produces<RegisteredModelVersion[]>();
        catalog.MapGet("/audit", (int? offset, int? limit, PlatformModelCatalog svc, CancellationToken ct) =>
            svc.AuditListAsync(offset, limit, ct)).Produces<PlatformModelAudit[]>();
        catalog.MapPost("/", (RegisterModelVersion request, PlatformModelCatalog svc, HttpContext http, CancellationToken ct) =>
            svc.RegisterAsync(request, Access.Actor(http.User), ct)).Produces<RegisteredModelVersion>();
        catalog.MapPut("/{id:guid}", (Guid id, SetModelVersionEnabled request, PlatformModelCatalog svc, HttpContext http, CancellationToken ct) =>
            svc.EnableAsync(id, request, Access.Actor(http.User), ct)).Produces(204);

        var providers = root.MapGroup("/organizations/{org:guid}/model-providers")
            .RequireAuthorization("org-admin").WithTags("Organization model providers");
        providers.MapGet("/", (Guid org, OrganizationProviderService svc, CancellationToken ct) => svc.ListAsync(org, ct));
        providers.MapPut("/{provider}", (Guid org, string provider, OrganizationProviderChange request, OrganizationProviderService svc,
            HttpContext http, CancellationToken ct) => svc.SetAsync(org, provider, request, Access.Actor(http.User), ct));
        var org = root.MapGroup("/organizations/{org:guid}/model-entitlements")
            .RequireAuthorization("org-admin").WithTags("Organization model entitlements");
        org.MapGet("/", (Guid org, int? offset, int? limit, ModelEntitlements svc, CancellationToken ct) =>
            svc.ListAsync(org, Guid.Empty, offset, limit, ct)).Produces<ModelEntitlement[]>();
        org.MapPut("/{id:guid}", (Guid org, Guid id, SetModelVersionEnabled request, ModelEntitlements svc, HttpContext http, CancellationToken ct) =>
            svc.SetAsync(org, Guid.Empty, id, request, Access.Actor(http.User), ct)).Produces(204);

        project.MapGet("/model-entitlements", (Guid org, Guid project, int? offset, int? limit, ModelEntitlements svc, CancellationToken ct) =>
            svc.ListAsync(org, project, offset, limit, ct)).RequireAuthorization(Access.Read).WithTags("Project model entitlements").Produces<ModelEntitlement[]>();
        project.MapPut("/model-entitlements/{id:guid}", (Guid org, Guid project, Guid id, SetModelVersionEnabled request, ModelEntitlements svc, HttpContext http, CancellationToken ct) =>
            svc.SetAsync(org, project, id, request, Access.Actor(http.User), ct)).RequireAuthorization("project-admin").WithTags("Project model entitlements").Produces(204);
        // Read-only compatibility endpoint; project admins can no longer create global price cards.
        project.MapGet("/model-versions", (Guid org, Guid project, int? offset, int? limit, ModelEntitlements svc, CancellationToken ct) =>
            svc.ListAsync(org, project, offset, limit, ct)).RequireAuthorization(Access.Read).WithTags("Models").Produces<ModelEntitlement[]>();
    }
}
