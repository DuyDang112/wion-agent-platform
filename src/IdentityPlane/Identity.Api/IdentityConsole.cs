using Microsoft.AspNetCore.Antiforgery;

namespace WionAgent.Identity.Api;

internal static class IdentityConsole
{
    private const string Index = "identity/index.html";

    internal static bool IsInstalled(IWebHostEnvironment environment) => environment.WebRootFileProvider.GetFileInfo(Index).Exists;

    internal static bool IsInstalled(HttpContext http) => IsInstalled(http.RequestServices.GetRequiredService<IWebHostEnvironment>());

    internal static void Map(WebApplication app)
    {
        if (!IsInstalled(app.Environment)) return;
        app.MapGet("/identity/interaction/login", (HttpContext http, IAntiforgery csrf, string? returnUrl) =>
            LoginEndpoints.IsBrowserRequest(returnUrl) ? FormToken(http, csrf) : Results.BadRequest());
        app.MapGet("/identity/interaction/logout", FormToken);
        app.MapFallbackToFile("/identity/{*path:nonfile}", Index);
    }

    private static IResult FormToken(HttpContext http, IAntiforgery csrf)
    {
        var token = csrf.GetAndStoreTokens(http);
        return Results.Ok(new { Name = token.FormFieldName, Value = token.RequestToken });
    }
}
