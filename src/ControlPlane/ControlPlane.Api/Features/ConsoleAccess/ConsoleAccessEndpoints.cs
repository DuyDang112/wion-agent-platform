using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

public sealed record ConsoleViewer(string Subject, string DisplayName, bool PlatformAdmin);
public sealed record ConsoleOrganizationAccess(DirectoryEntry Organization, bool Admin);
public sealed record ConsoleProjectAccess(DirectoryEntry Project, bool Read, bool Edit, bool Publish, bool Operate, bool Admin);

internal static class ConsoleAccessEndpoints
{
    internal static void Map(RouteGroupBuilder root, RouteGroupBuilder projectRoutes)
    {
        root.MapGet("/access", (HttpContext http, IConfiguration configuration) =>
        {
            var subject = Access.Actor(http.User);
            return TypedResults.Ok(new ConsoleViewer(subject, http.User.FindFirstValue("name") ?? subject,
                Access.IsPlatformAdmin(subject, configuration)));
        }).WithTags("Console access").AddEndpointFilter(HumanOnly);

        root.MapGet("/organizations/{org:guid}/access", async (Guid org, HttpContext http, IAuthorizationService authorization,
            DirectoryQueries directory, CancellationToken ct) =>
        {
            if (!http.Items.TryGetValue(ProjectAccess.Key, out var value) || value is not ProjectAccess { Visible: true })
                return ApiResults.Error("organization_access_denied", 403);
            if (await directory.FindAsync(org, Guid.Empty, ct) is not { } organization) return ApiResults.Missing();
            var admin = await AllowsAsync(authorization, http, "org-admin");
            return Results.Ok(new ConsoleOrganizationAccess(organization, admin));
        }).WithTags("Console access").Produces<ConsoleOrganizationAccess>().AddEndpointFilter(HumanOnly);

        projectRoutes.MapGet("/access", async (Guid org, Guid project, HttpContext http, IAuthorizationService authorization,
            DirectoryQueries directory, CancellationToken ct) =>
        {
            if (await directory.FindAsync(org, project, ct) is not { } entry) return ApiResults.Missing();
            return Results.Ok(new ConsoleProjectAccess(entry,
                await AllowsAsync(authorization, http, Access.Read),
                await AllowsAsync(authorization, http, Access.Edit),
                await AllowsAsync(authorization, http, Access.Publish),
                await AllowsAsync(authorization, http, Access.Operate),
                await AllowsAsync(authorization, http, "project-admin")));
        }).WithTags("Console access").Produces<ConsoleProjectAccess>().AddEndpointFilter(HumanOnly);
    }

    private static async ValueTask<object?> HumanOnly(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        if (http.User.Identity?.AuthenticationType == ServiceAccountAuthentication.SchemeName)
            return ApiResults.Error("human_required", 403);
        return await next(context);
    }

    private static async Task<bool> AllowsAsync(IAuthorizationService authorization, HttpContext http, string policy) =>
        (await authorization.AuthorizeAsync(http.User, http, policy)).Succeeded;
}
