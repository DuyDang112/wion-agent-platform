using Microsoft.Extensions.DependencyInjection;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>
/// Registers a dedicated connector transport and the keyed adapters allowed for the worker role.
/// </summary>
public static class ConnectorRegistration
{
    public static IServiceCollection AddRegisteredConnectors(
        this IServiceCollection services,
        bool includeMutation)
    {
        services.AddSingleton(_ => new ConnectorTransport(new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 8
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        }, McpEgress.CreateClient(), includeMutation ? HttpTaskTrust.CreateClient() : null));
        services.AddSingleton<McpConnector>();
        services.AddSingleton(_ => ProviderCredentialVault.Load());
        services.AddScoped<McpConnectionResolver>();
        services.AddSingleton(_ => new McpClientCredentialsTokenClient(McpEgress.CreateClient()));
        services.AddSingleton(_ => new McpOAuthTokenEndpoint(McpEgress.CreateClient()));
        services.AddSingleton<McpRefreshStore>();
        services.AddScoped<IToolDispatchAuthority>(sp => sp.GetRequiredService<ToolCallAuthority>());
        services.AddScoped<IToolCallStore>(sp => sp.GetRequiredService<ToolCallStore>());
        services.AddScoped<IToolInvoker, ToolInvoker>();
        services.AddKeyedScoped<IToolAdapter, RegisteredMcpToolAdapter>(McpRegistry.Handler);
        Register(ConnectorRoute.FromEnvironment("orders.http-lookup.v1", "/lookup", false));
        Register(ConnectorRoute.FromEnvironment("orders.mcp-lookup.v1", "/mcp", false, "lookup_order"));
        if (includeMutation)
        {
            Register(ConnectorRoute.FromEnvironment("orders.record-review.v1", "/record-review", true));
            services.AddScoped<HttpTaskOperationResolver>();
            services.AddKeyedSingleton(TaskSpec.HttpHandler, (_, _) => new McpClientCredentialsTokenClient(HttpTaskTrust.CreateClient()));
            services.AddKeyedScoped<IToolAdapter, HttpTaskAdapter>(TaskSpec.HttpHandler);
        }
        return services;

        void Register(ConnectorRoute route) => services.AddKeyedScoped<IToolAdapter>(route.Handler, (sp, _) =>
            new FixedConnectorAdapter(route, sp.GetRequiredService<ConnectorTransport>(), sp.GetRequiredService<McpConnector>()));
    }
}
