namespace WionAgent.Runtime.Infrastructure;

/// <summary>Trusted, host-provisioned endpoints only. Neither the workflow nor input can supply URL, headers or method.</summary>
public sealed record ConnectorRoute(string Handler, Uri? Endpoint, bool Mutation, string? McpTool = null)
{
    public static ConnectorRoute FromEnvironment(string handler, string path, bool mutation, string? mcpTool = null)
    {
        var raw = Environment.GetEnvironmentVariable("WION_CONNECTOR_BASE_URL");
        if (raw is null) return new(handler, null, mutation, mcpTool);
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/" ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" &&
                 Environment.GetEnvironmentVariable("WION_ALLOW_LOCAL_HTTP") == "true" &&
                 (uri.IsLoopback || uri.Host == "connector-demo"))))
            throw new InvalidOperationException("Invalid trusted connector origin; HTTPS required outside local demo.");
        return new(handler, new Uri(uri, path), mutation, mcpTool);
    }
}
