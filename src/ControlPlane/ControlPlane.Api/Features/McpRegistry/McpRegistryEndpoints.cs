using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

internal static class McpRegistryEndpoints
{
    internal static void Map(RouteGroupBuilder project)
    {
        var group = project.MapGroup("/mcp").RequireAuthorization("project-admin").WithTags("Project MCP registry");
        group.MapGet("/servers", (McpRegistryQueries q, CancellationToken ct) => q.ServersAsync(ct));
        group.MapPost("/servers", (RegisterMcpServer r, McpRegistryService s, HttpContext h, CancellationToken ct) =>
            s.RegisterServerAsync(r, Access.Actor(h.User), ct));
        group.MapGet("/connections", (McpRegistryQueries q, CancellationToken ct) => q.ConnectionsAsync(ct));
        group.MapPut("/connections/{id:guid}", (Guid id, SetMcpConnection r, McpRegistryService s, HttpContext h, CancellationToken ct) =>
            s.SetConnectionAsync(id, r, Access.Actor(h.User), ct));
        group.MapGet("/tools", (McpRegistryQueries q, CancellationToken ct) => q.ToolsAsync(ct));
        group.MapPost("/connections/{id:guid}/discover", (Guid id, McpDiscovery service, HttpContext h, CancellationToken ct) =>
            service.ListAsync(id, Access.Actor(h.User), ct));
        group.MapPost("/connections/{id:guid}/sync-tool", (Guid id, SyncMcpTool r, McpDiscovery service, HttpContext h, CancellationToken ct) =>
            service.SyncAsync(id, r, Access.Actor(h.User), ct));
        group.MapPost("/tools", (RegisterMcpTool r, McpRegistryService s, HttpContext h, CancellationToken ct) =>
            s.RegisterToolAsync(r, Access.Actor(h.User), ct));
        group.MapPut("/tools/{id:guid}/permission", (Guid id, SetMcpPermission r, McpRegistryService s, HttpContext h, CancellationToken ct) =>
            s.SetPermissionAsync(id, r, Access.Actor(h.User), ct));
        group.MapPost("/oauth/begin", (BeginMcpOAuth r, McpOAuthService s, HttpContext h, CancellationToken ct) =>
            s.BeginAsync(r, Access.Actor(h.User), ct));
        group.MapPost("/oauth/complete", (CompleteMcpOAuth r, McpOAuthService s, HttpContext h, CancellationToken ct) =>
            s.CompleteAsync(r, Access.Actor(h.User), ct));
    }
}
