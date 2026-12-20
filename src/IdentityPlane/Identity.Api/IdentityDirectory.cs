using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenIddict.EntityFrameworkCore.Models;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WionAgent.Identity.Api;

internal static class IdentityDirectory
{
    private const int PageSize = 25;

    internal static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/me", (HttpContext http) =>
            Results.Ok(new { Subject = http.User.FindFirstValue(Claims.Subject), Username = http.User.FindFirstValue(Claims.Name) }));
        group.MapGet("/overview", OverviewAsync);
        group.MapGet("/users", UsersAsync);
        group.MapGet("/clients", ClientsAsync);
        group.MapGet("/configuration", (IdentitySettings settings, IOptionsMonitor<OpenIddictServerOptions> options) =>
            Results.Ok(new
            {
                Issuer = settings.Issuer.AbsoluteUri, ConsoleClientId = IdentitySettings.ConsoleClient,
                RedirectUri = settings.ConsoleRedirect.AbsoluteUri, ApiScope = IdentitySettings.ApiScope,
                AccessTokenMinutes = options.CurrentValue.AccessTokenLifetime?.TotalMinutes,
                AuthorizationCodeMinutes = options.CurrentValue.AuthorizationCodeLifetime?.TotalMinutes,
                MachineScopes = options.CurrentValue.Scopes.Where(scope => scope.StartsWith("mcp_", StringComparison.Ordinal)).Order()
            }));
    }

    private static async Task<IResult> OverviewAsync(IdentityDatabase db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var users = await db.Users.AsNoTracking().GroupBy(_ => 1).Select(rows => new
        {
            Total = rows.Count(),
            Restricted = rows.Count(user => user.LockoutEnabled && user.LockoutEnd > now)
        }).SingleOrDefaultAsync(ct);
        var clients = await db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking().CountAsync(ct);
        return Results.Ok(new { Users = users?.Total ?? 0, RestrictedUsers = users?.Restricted ?? 0, Clients = clients });
    }

    private static async Task<IResult> UsersAsync(string? search, int? page, IdentityDatabase db,
        ILookupNormalizer normalizer, CancellationToken ct)
    {
        var current = page ?? 1;
        if (!ValidSearch(search, current)) return Results.BadRequest();
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var normalized = normalizer.NormalizeName(term)!;
            query = query.Where(user => user.Id == term || user.NormalizedUserName!.StartsWith(normalized));
        }
        var now = DateTimeOffset.UtcNow;
        var rows = await query.OrderBy(user => user.NormalizedUserName).ThenBy(user => user.Id)
            .Skip((current - 1) * PageSize).Take(PageSize + 1)
            .Select(user => new UserRow(user.Id, user.UserName,
                user.LockoutEnabled && user.LockoutEnd == DateTimeOffset.MaxValue ? "disabled" :
                user.LockoutEnabled && user.LockoutEnd > now ? "locked" : "active")).ToListAsync(ct);
        return Results.Ok(new { Items = rows.Take(PageSize), Page = current, HasNext = rows.Count > PageSize && current < 10_000 });
    }

    private static async Task<IResult> ClientsAsync(string? search, int? page, IdentityDatabase db,
        IdentitySettings settings, CancellationToken ct)
    {
        var current = page ?? 1;
        if (!ValidSearch(search, current)) return Results.BadRequest();
        var query = db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking().Where(client => client.ClientId != null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(client => client.ClientId!.StartsWith(term));
        }
        var rows = await query.OrderBy(client => client.ClientId).Skip((current - 1) * PageSize).Take(PageSize + 1)
            .Select(client => new { client.ClientId, client.Properties }).ToListAsync(ct);
        var items = rows.Take(PageSize).Select(client => DescribeClient(client.ClientId!, client.Properties, settings)).ToArray();
        return Results.Ok(new { Items = items, Page = current, HasNext = rows.Count > PageSize && current < 10_000 });
    }

    private static ClientRow DescribeClient(string clientId, string? properties, IdentitySettings settings)
    {
        if (!string.IsNullOrEmpty(properties))
        {
            using var document = JsonDocument.Parse(properties);
            if (document.RootElement.TryGetProperty(IdentityAdministration.Binding, out var value) &&
                value.Deserialize<IdentityAdministration.MachineRegistration>() is { } machine)
                return MachineRow(machine.Profile, "managed", machine.Enabled, machine.Revision.ToString(CultureInfo.InvariantCulture));
        }
        if (settings.Machines.TryGetValue(clientId, out var profile)) return MachineRow(profile, "configured", true, null);
        return new ClientRow(clientId, IdentitySettings.IsHumanClient(clientId) ? "browser" : "system", true,
            null, null, null, null, null);
    }

    private static ClientRow MachineRow(MachineClientProfile profile, string kind, bool enabled, string? revision) =>
        new(profile.ClientId, kind, enabled, profile.OrganizationId, profile.ProjectId, profile.Scope, profile.Resource, revision);

    private static bool ValidSearch(string? search, int page) => search is null or { Length: <= 256 } && page is >= 1 and <= 10_000;

    private sealed record UserRow(string Subject, string? Username, string Status);
    private sealed record ClientRow(string ClientId, string Kind, bool Enabled, Guid? OrganizationId, Guid? ProjectId,
        string? Scope, string? Audience, string? Revision);
}
