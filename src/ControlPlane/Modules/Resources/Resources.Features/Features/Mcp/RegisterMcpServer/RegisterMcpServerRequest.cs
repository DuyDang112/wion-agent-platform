namespace WionAgent.ControlPlane.Resources.Features;

public sealed record RegisterMcpServer(
    Guid Id,
    string Name,
    string Kind,
    string Endpoint,
    string? TokenEndpoint = null,
    string? Audience = null,
    string? Scopes = null,
    string? AuthorizationEndpoint = null,
    string? RedirectUri = null);
