using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace WionAgent.Identity.Api;

internal static class LoginEndpoints
{
    internal static void Map(WebApplication app)
    {
        app.MapGet("/login", (HttpContext http, IAntiforgery csrf, string? returnUrl) =>
        {
            if (!AllowedReturn(returnUrl)) return Results.BadRequest();
            http.Response.Headers.CacheControl = "no-store";
            var token = csrf.GetAndStoreTokens(http);
            var encode = HtmlEncoder.Default;
            return Results.Content($"""
                <!doctype html><html lang="en"><head><meta charset="utf-8"><title>WionAgent sign in</title></head>
                <body><main><h1>WionAgent sign in</h1><form method="post" action="/login">
                <input type="hidden" name="{encode.Encode(token.FormFieldName)}" value="{encode.Encode(token.RequestToken!)}">
                <input type="hidden" name="returnUrl" value="{encode.Encode(returnUrl!)}">
                <label>Username <input name="username" autocomplete="username" maxlength="256" required></label>
                <label>Password <input name="password" type="password" autocomplete="current-password" maxlength="512" required></label>
                <button type="submit">Sign in</button></form></main></body></html>
                """, "text/html");
        });
        app.MapPost("/login", async (HttpContext http, IAntiforgery csrf, SignInManager<IdentityUser> signIn) =>
        {
            if (!http.Request.HasFormContentType) return Results.BadRequest();
            try { await csrf.ValidateRequestAsync(http); }
            catch (AntiforgeryValidationException) { return Results.BadRequest(); }
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            string user = form["username"].ToString(), password = form["password"].ToString(), url = form["returnUrl"].ToString();
            if (!AllowedReturn(url) || user.Length is < 1 or > 256 || password.Length is < 1 or > 512)
                return Results.BadRequest();
            var result = await signIn.PasswordSignInAsync(user, password, false, lockoutOnFailure: true);
            var interactive = IsBrowserRequest(url) && AcceptsHtml(http) && IdentityConsole.IsInstalled(http);
            if (result.Succeeded)
            {
                // Commit a same-origin document before navigating to a registered external callback.
                var next = interactive ? QueryHelpers.AddQueryString(IdentitySettings.ConsolePath + "resume", "returnUrl", url) : url;
                return Results.LocalRedirect(next);
            }
            if (interactive)
                return Results.LocalRedirect(QueryHelpers.AddQueryString(LoginPage(url), "failed", "1"));
            return Results.Content("Sign in failed.", "text/plain", statusCode: 401);
        });
    }

    internal static string LoginPage(string returnUrl) =>
        QueryHelpers.AddQueryString(IdentitySettings.ConsolePath + "sign-in", "returnUrl", returnUrl);

    internal static bool AcceptsHtml(HttpContext http) => http.Request.GetTypedHeaders().Accept.Any(value =>
        value.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) && value.Quality != 0);

    internal static bool IsBrowserRequest(string? url)
    {
        if (!AllowedReturn(url)) return false;
        var query = url!.IndexOf('?');
        return query >= 0 && QueryHelpers.ParseQuery(url[query..]).TryGetValue("client_id", out var clientId) &&
            clientId.Count == 1 && IdentitySettings.IsHumanClient(clientId[0]);
    }

    private static bool AllowedReturn(string? url) => url is { Length: <= 8192 } &&
        (url == "/connect/authorize" || url.StartsWith("/connect/authorize?", StringComparison.Ordinal)) &&
        !url.Any(c => c is '\r' or '\n' or '\\');
}
