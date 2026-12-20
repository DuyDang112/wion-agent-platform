using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WionAgent.Identity.Api;

internal static class IdentityAdministration
{
    internal const string Binding = "wion_machine";
    internal sealed record CreateUser(string Username, string Password)
    {
        public override string ToString() => "Create identity user [redacted]";
    }

    internal sealed record RegisterMachine(string ClientId, Guid OrganizationId, Guid ProjectId, string Scope, string Audience);
    internal sealed record ChangeMachine(long ExpectedRevision, bool Revoke);
    internal sealed record MachineRegistration(MachineClientProfile Profile, long Revision, bool Enabled);

    internal static void Map(WebApplication app)
    {
        var group = app.MapGroup("/v1/identity").RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser().RequireClaim("wion_actor_type", "human"));
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var subject = http.User.FindFirstValue(Claims.Subject);
            var users = http.RequestServices.GetRequiredService<UserManager<IdentityUser>>();
            var operators = (app.Configuration["WION_IDENTITY_ADMIN_SUBJECTS"] ?? "").Split(';',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (subject is null || !operators.Contains(subject, StringComparer.Ordinal) ||
                !http.User.HasScope(IdentitySettings.ApiScope) || await users.FindByIdAsync(subject) is not { } user ||
                !await IdentityAccessState.IsCurrentAsync(http.User, users, user)) return Results.StatusCode(403);
            return await next(context);
        });

        IdentityDirectory.Map(group);
        group.MapPost("/users", async (CreateUser request, UserManager<IdentityUser> users) =>
        {
            if (request.Username is not { Length: >= 1 and <= 128 } || request.Password is not { Length: >= 12 and <= 512 })
                return Results.BadRequest();
            var user = new IdentityUser { UserName = request.Username, LockoutEnabled = true };
            return (await users.CreateAsync(user, request.Password)).Succeeded ? Results.Ok(new { Subject = user.Id }) : Results.Conflict();
        });
        group.MapPost("/users/{subject}/disable", async (string subject, HttpContext http, UserManager<IdentityUser> users,
            IOpenIddictTokenManager tokens, IdentityDatabase db, CancellationToken ct) =>
        {
            if (subject == http.User.FindFirstValue(Claims.Subject)) return Results.BadRequest();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var user = await users.FindByIdAsync(subject);
            if (user is null) return Results.NotFound();
            if (!(await users.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue)).Succeeded ||
                !(await users.UpdateSecurityStampAsync(user)).Succeeded) return Results.Conflict();
            await tokens.RevokeBySubjectAsync(subject, ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
        group.MapPost("/users/{subject}/enable", async (string subject, UserManager<IdentityUser> users) =>
        {
            var user = await users.FindByIdAsync(subject);
            if (user is null) return Results.NotFound();
            if (user.LockoutEnd != DateTimeOffset.MaxValue) return Results.Conflict();
            return (await users.SetLockoutEndDateAsync(user, null)).Succeeded ? Results.NoContent() : Results.Conflict();
        });
        group.MapPost("/users/{subject}/revoke-sessions", async (string subject, HttpContext http,
            UserManager<IdentityUser> users, IOpenIddictTokenManager tokens, IdentityDatabase db, CancellationToken ct) =>
        {
            if (subject == http.User.FindFirstValue(Claims.Subject)) return Results.BadRequest();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var user = await users.FindByIdAsync(subject);
            if (user is null) return Results.NotFound();
            if (!(await users.UpdateSecurityStampAsync(user)).Succeeded) return Results.Conflict();
            await tokens.RevokeBySubjectAsync(subject, ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
        group.MapPost("/clients", RegisterAsync);
        group.MapPut("/clients/{clientId}/credential", ChangeAsync);
    }

    private static async Task<IResult> RegisterAsync(RegisterMachine request, IOpenIddictApplicationManager manager,
        Microsoft.Extensions.Options.IOptionsMonitor<OpenIddict.Server.OpenIddictServerOptions> options, CancellationToken ct)
    {
        var profile = new MachineClientProfile(request.ClientId, request.Scope, request.Audience,
            request.OrganizationId, request.ProjectId, "DYNAMIC");
        if (!profile.Valid || !options.CurrentValue.Scopes.Contains(profile.Scope)) return Results.BadRequest();
        if (await manager.FindByClientIdAsync(request.ClientId, ct) is not null) return Results.Conflict();
        var secret = NewSecret();
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = request.ClientId, ClientType = ClientTypes.Confidential, ClientSecret = secret,
            Permissions = { Permissions.Endpoints.Token, Permissions.Endpoints.Revocation,
                Permissions.GrantTypes.ClientCredentials, Permissions.Prefixes.Scope + request.Scope }
        };
        descriptor.Properties[Binding] = JsonSerializer.SerializeToElement(new MachineRegistration(profile, 1, true));
        try { await manager.CreateAsync(descriptor, ct); }
        catch (OpenIddictExceptions.ValidationException) { return Results.Conflict(); }
        catch (DbUpdateException) { return Results.Conflict(); }
        return Results.Ok(new { request.ClientId, Secret = secret, Revision = 1 });
    }

    private static async Task<IResult> ChangeAsync(string clientId, ChangeMachine request, IdentityDatabase db,
        IOpenIddictApplicationManager manager, IOpenIddictTokenManager tokens, CancellationToken ct)
    {
        if (request.ExpectedRevision is < 1 or long.MaxValue) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await manager.FindByClientIdAsync(clientId, ct) is not { } application) return Results.NotFound();
        var descriptor = new OpenIddictApplicationDescriptor();
        await manager.PopulateAsync(descriptor, application, ct);
        if (!descriptor.Properties.TryGetValue(Binding, out var json) ||
            json.Deserialize<MachineRegistration>() is not { Enabled: true } machine ||
            machine.Revision != request.ExpectedRevision) return Results.Conflict();
        var next = machine with { Revision = machine.Revision + 1, Enabled = !request.Revoke };
        descriptor.Properties[Binding] = JsonSerializer.SerializeToElement(next);
        var secret = NewSecret();
        descriptor.ClientSecret = secret;
        try
        {
            await manager.UpdateAsync(application, descriptor, ct);
            await tokens.RevokeByApplicationIdAsync((await manager.GetIdAsync(application, ct))!, ct);
            await tx.CommitAsync(ct);
        }
        catch (OpenIddictExceptions.ConcurrencyException) { return Results.Conflict(); }
        return request.Revoke ? Results.NoContent() : Results.Ok(new { ClientId = clientId, Secret = secret, next.Revision });
    }

    internal static async Task<MachineRegistration?> ReadMachineAsync(IOpenIddictApplicationManager manager,
        IdentitySettings settings, string? clientId, CancellationToken ct, string? presentedSecret = null)
    {
        if (clientId is null || await manager.FindByClientIdAsync(clientId, ct) is not { } application) return null;
        if (presentedSecret is not null && !await manager.ValidateClientSecretAsync(application, presentedSecret, ct)) return null;
        var properties = await manager.GetPropertiesAsync(application, ct);
        if (properties.TryGetValue(Binding, out var json))
            return json.Deserialize<MachineRegistration>() is { Enabled: true } registration ? registration : null;
        return settings.Machines.TryGetValue(clientId, out var profile) ? new(profile, 0, true) : null;
    }

    private static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
}
