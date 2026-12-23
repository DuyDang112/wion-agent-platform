namespace WionAgent.ControlPlane.Resources.Features;

public sealed record McpServerInfo(
    Guid Id,
    string Name,
    string Kind,
    string Endpoint,
    string TokenEndpoint,
    string Audience,
    string Scopes,
    string AuthorizationEndpoint,
    string RedirectUri);

public sealed record McpConnectionInfo(
    Guid Id,
    Guid ServerId,
    string Mode,
    bool Enabled,
    long Revision,
    DateTimeOffset? ExpiresAt);

public sealed record McpToolInfo(
    Guid Id,
    Guid ConnectionId,
    Guid CapabilityVersionId,
    string Reference,
    string RemoteName,
    string Description,
    string InputSchema,
    string OutputSchema,
    bool Enabled,
    long Revision);
