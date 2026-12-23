using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public static class McpOAuthRoutes
{
    public static bool AllowedAuthorization(string value) => Allowed(value, "WION_MCP_AUTHORIZATION_ENDPOINTS");

    public static bool AllowedRedirect(string value) => Allowed(value, "WION_MCP_REDIRECT_URIS");

    internal static Uri? TrustedToken(McpOAuthRoute route) =>
        McpRegistry.TrustedEndpoint(route.Endpoint) is not null &&
        McpRegistry.TrustedEndpoint(route.TokenEndpoint, token: true) is { } token &&
        AllowedAuthorization(route.AuthorizationEndpoint) && AllowedRedirect(route.RedirectUri) &&
        McpRegistry.TrustedOAuthRoute(
            route.Endpoint, route.TokenEndpoint, route.AuthorizationEndpoint, route.RedirectUri)
            ? token
            : null;

    private static bool Allowed(
        string value,
        string variable) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Query.Length == 0 &&
        (Environment.GetEnvironmentVariable(variable) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Contains(uri.AbsoluteUri, StringComparer.Ordinal);
}

internal sealed record McpOAuthRoute(
    Guid ServerId,
    string Endpoint,
    string TokenEndpoint,
    string AuthorizationEndpoint,
    string RedirectUri,
    string Scopes);
