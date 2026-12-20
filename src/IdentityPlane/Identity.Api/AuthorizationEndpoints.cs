using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WionAgent.Identity.Api;

internal static class AuthorizationEndpoints
{
    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    internal static void Map(WebApplication app)
    {
        // OpenIddict validates each first-party client's registered redirect, grant and PKCE.
        app.MapGet("/connect/authorize", AuthorizeAsync);
        app.MapPost("/connect/token", TokenAsync);
        app.MapGet("/connect/logout", LogoutConfirmation);
        app.MapPost("/connect/logout", LogoutAsync);
    }

    private static async Task<IResult> AuthorizeAsync(HttpContext http, UserManager<IdentityUser> users)
    {
        var request = http.GetOpenIddictServerRequest()!;
        if (!IdentitySettings.IsHumanClient(request.ClientId) || !request.HasScope(IdentitySettings.ApiScope))
            return Deny(Errors.InvalidScope);
        if (request.HasPromptValue(PromptValues.Login) || request.HasPromptValue(PromptValues.Consent) || request.MaxAge is not null) return Deny(Errors.InteractionRequired);
        var auth = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!auth.Succeeded || auth.Principal is null)
        {
            if (request.HasPromptValue(PromptValues.None)) return Deny(Errors.LoginRequired);
            var returnUrl = http.Request.Path + http.Request.QueryString;
            if (IdentityConsole.IsInstalled(http) &&
                (request.ClientId == IdentitySettings.ConsoleClient || LoginEndpoints.AcceptsHtml(http)))
                return Results.LocalRedirect(LoginEndpoints.LoginPage(returnUrl));
            return Results.Challenge(new AuthenticationProperties { RedirectUri = returnUrl },
                [IdentityConstants.ApplicationScheme]);
        }
        var user = await users.GetUserAsync(auth.Principal);
        if (user is null || await users.IsLockedOutAsync(user)) return Deny(Errors.AccessDenied);
        var identity = Human(user);
        identity.SetScopes(request.GetScopes());
        identity.SetResources(IdentitySettings.ApiResource);
        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: Scheme);
    }

    private static async Task<IResult> TokenAsync(HttpContext http, IdentitySettings settings, UserManager<IdentityUser> users,
        IOpenIddictApplicationManager applications)
    {
        var request = http.GetOpenIddictServerRequest()!;
        // A client has exactly one pre-bound resource. Never let a request override it.
        if (http.Request.HasFormContentType && (http.Request.Form.ContainsKey("resource") ||
            http.Request.Form.ContainsKey("audience"))) return Deny(Errors.InvalidRequest);
        if (request.IsClientCredentialsGrantType())
        {
            var registration = request.ClientSecret is null ? null :
                await IdentityAdministration.ReadMachineAsync(applications, settings, request.ClientId, http.RequestAborted, request.ClientSecret);
            if (registration?.Profile is not { } machine ||
                request.GetScopes().Length != 1 || !request.HasScope(machine.Scope))
                return Deny(Errors.InvalidScope);
            var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType);
            identity.SetClaim(Claims.Subject, "service:" + machine.ClientId);
            identity.SetClaim("wion_actor_type", "machine");
            identity.SetClaim("org", machine.OrganizationId.ToString());
            identity.SetClaim("project", machine.ProjectId.ToString());
            identity.SetClaim(IdentityAccessState.ClientRevision, registration.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture));
            identity.SetScopes(machine.Scope);
            identity.SetResources(machine.Resource);
            identity.SetDestinations(_ => [Destinations.AccessToken]);
            return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: Scheme);
        }
        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            var auth = await http.AuthenticateAsync(Scheme);
            if (!auth.Succeeded || auth.Principal is null ||
                auth.Principal.GetClaim(Claims.Subject) is not { } subject ||
                !IdentitySettings.IsHumanClient(request.ClientId)) return Deny(Errors.InvalidGrant);
            var user = await users.FindByIdAsync(subject);
            if (user is null || await users.IsLockedOutAsync(user) ||
                auth.Principal.GetClaim("wion_security_stamp") != await users.GetSecurityStampAsync(user))
                return Deny(Errors.InvalidGrant);
            // Preserve OpenIddict's authorization/token metadata and original granted scopes. No privilege expansion.
            if (request.IsRefreshTokenGrantType() && request.GetScopes().Length > 0)
                auth.Principal.SetScopes(request.GetScopes());
            return Results.SignIn(auth.Principal, authenticationScheme: Scheme);
        }
        return Deny(Errors.UnsupportedGrantType);
    }

    private static IResult LogoutConfirmation(HttpContext http, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery)
    {
        var token = antiforgery.GetAndStoreTokens(http);
        var encode = System.Text.Encodings.Web.HtmlEncoder.Default;
        return Results.Content($"""
            <!doctype html><html lang="en"><title>Sign out</title><form method="post" action="/connect/logout">
            <input type="hidden" name="{encode.Encode(token.FormFieldName)}" value="{encode.Encode(token.RequestToken!)}">
            <button type="submit">Sign out of WionAgent</button></form></html>
            """, "text/html");
    }

    private static async Task<IResult> LogoutAsync(HttpContext http, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery,
        UserManager<IdentityUser> users, IOpenIddictTokenManager tokens)
    {
        if (!http.Request.HasFormContentType) return Results.BadRequest();
        try { await antiforgery.ValidateRequestAsync(http); }
        catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException) { return Results.BadRequest(); }
        var cookie = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (cookie.Principal is not null && await users.GetUserAsync(cookie.Principal) is { } user)
        {
            if (!(await users.UpdateSecurityStampAsync(user)).Succeeded) return Results.Conflict();
            await tokens.RevokeBySubjectAsync(user.Id, http.RequestAborted);
            await http.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
        return Results.SignOut(authenticationSchemes: [Scheme]);
    }

    private static ClaimsIdentity Human(IdentityUser user)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id);
        identity.SetClaim(Claims.Name, user.UserName);
        identity.SetClaim("wion_actor_type", "human");
        identity.SetClaim("wion_security_stamp", user.SecurityStamp);
        identity.SetClaim(IdentityAccessState.Session, IdentityAccessState.SessionVersion(user.SecurityStamp!));
        identity.SetDestinations(c => c.Type == "wion_security_stamp" ? [] :
            c.Type == Claims.Name ? [Destinations.AccessToken, Destinations.IdentityToken] : [Destinations.AccessToken]);
        return identity;
    }

    private static IResult Deny(string error) => Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
    { [OpenIddictServerAspNetCoreConstants.Properties.Error] = error }), [Scheme]);
}
