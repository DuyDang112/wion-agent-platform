using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WionAgent.Identity.Api;

/// <summary>Explicit deployment provisioning. Development may also initialize its disposable database on startup.</summary>
internal static class IdentityBootstrap
{
    internal static async Task InitializeAsync(WebApplication app, IdentitySettings settings, bool provisionOnly)
    {
        var bootstrap = app.Configuration.GetValue<bool>("WION_IDENTITY_BOOTSTRAP");
        if (!provisionOnly && !bootstrap) return;
        if (!provisionOnly && !settings.Development) throw new InvalidOperationException("Run production provisioning separately.");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDatabase>();
        if (!provisionOnly) await db.Database.MigrateAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var subject = app.Configuration["WION_IDENTITY_SEED_SUBJECT"] ?? throw new InvalidOperationException("Seed subject required.");
        var username = app.Configuration["WION_IDENTITY_SEED_USERNAME"] ?? throw new InvalidOperationException("Seed username required.");
        var password = app.Configuration["WION_IDENTITY_SEED_PASSWORD"] ?? throw new InvalidOperationException("Seed password required.");
        if (subject.StartsWith("service:", StringComparison.Ordinal) || subject.Length is < 1 or > 256)
            throw new InvalidOperationException("Invalid human subject.");
        if (await users.FindByIdAsync(subject) is null)
        {
            var result = await users.CreateAsync(new IdentityUser { Id = subject, UserName = username, LockoutEnabled = true }, password);
            if (!result.Succeeded) throw new InvalidOperationException("Identity seed user failed.");
        }
        var apps = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var web = await apps.FindByClientIdAsync(IdentitySettings.WebClient);
        if (web is null)
        {
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = IdentitySettings.WebClient, ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Implicit, RedirectUris = { settings.Redirect },
                Permissions = { Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                    Permissions.Endpoints.Revocation, Permissions.Endpoints.EndSession,
                    Permissions.ResponseTypes.Code, Permissions.Scopes.Profile,
                    Permissions.Prefixes.Scope + IdentitySettings.ApiScope },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            };
            if (settings.WebLogoutRedirect is { } logout)
                descriptor.PostLogoutRedirectUris.Add(logout);
            await apps.CreateAsync(descriptor);
        }
        else
        {
            var descriptor = new OpenIddictApplicationDescriptor();
            await apps.PopulateAsync(descriptor, web);
            var changed = descriptor.Permissions.Add(Permissions.Endpoints.Revocation);
            changed |= descriptor.Permissions.Add(Permissions.Endpoints.EndSession);
            if (settings.WebLogoutRedirect is { } logout)
            {
                if (!await apps.ValidateRedirectUriAsync(web, settings.Redirect.AbsoluteUri))
                    throw new InvalidOperationException("The registered web client callback differs from the console configuration. Update the existing registration offline before serving the console.");
                changed |= descriptor.PostLogoutRedirectUris.Add(logout);
            }
            if (changed) await apps.UpdateAsync(web, descriptor);
        }
        var console = await apps.FindByClientIdAsync(IdentitySettings.ConsoleClient);
        if (console is null)
        {
            await apps.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = IdentitySettings.ConsoleClient, ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Implicit, RedirectUris = { settings.ConsoleRedirect },
                PostLogoutRedirectUris = { settings.ConsoleLogoutRedirect },
                Permissions = { Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
                    Permissions.Endpoints.EndSession, Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code, Permissions.Scopes.Profile,
                    Permissions.Prefixes.Scope + IdentitySettings.ApiScope },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            });
        }
        else if (!await apps.ValidateRedirectUriAsync(console, settings.ConsoleRedirect.AbsoluteUri) ||
                 !await apps.ValidatePostLogoutRedirectUriAsync(console, settings.ConsoleLogoutRedirect.AbsoluteUri))
        {
            throw new InvalidOperationException("The registered identity console belongs to a different issuer.");
        }
        foreach (var machine in settings.Machines.Values)
        {
            if (await apps.FindByClientIdAsync(machine.ClientId) is not null) continue;
            var secret = app.Configuration[machine.SecretEnv];
            if (secret is not { Length: >= 32 }) throw new InvalidOperationException("Strong machine secret required.");
            await apps.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = machine.ClientId, ClientType = ClientTypes.Confidential, ClientSecret = secret,
                Permissions = { Permissions.Endpoints.Token, Permissions.Endpoints.Revocation, Permissions.GrantTypes.ClientCredentials,
                    Permissions.Prefixes.Scope + machine.Scope }
            });
        }
        await RegisterResourceAsync("WION_IDENTITY_RESOURCE_CLIENT_SECRET", app.Configuration["WION_IDENTITY_RESOURCE_CLIENT_ID"]);
        await RegisterResourceAsync("WION_IDENTITY_API_INTROSPECTION_SECRET", IdentitySettings.ApiResource);

        async Task RegisterResourceAsync(string variable, string? resourceId)
        {
            var secret = app.Configuration[variable];
            if (resourceId is null || secret is null || await apps.FindByClientIdAsync(resourceId) is not null) return;
            if (secret is not { Length: >= 32 }) throw new InvalidOperationException("Strong resource client secret required.");
            await apps.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = resourceId, ClientType = ClientTypes.Confidential, ClientSecret = secret,
                Permissions = { Permissions.Endpoints.Introspection }
            });
        }
    }
}
