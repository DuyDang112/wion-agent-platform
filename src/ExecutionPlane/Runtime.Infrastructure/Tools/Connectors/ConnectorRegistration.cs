using Microsoft.Extensions.DependencyInjection;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Separate pooled client from model transport. Agent hosts never register mutation routes.</summary>
public static class ConnectorRegistration
{
    public static IServiceCollection AddRegisteredConnectors(this IServiceCollection services, bool includeMutation)
    {
        services.AddSingleton(_ => new ConnectorTransport(new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(3), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 8
        }) { Timeout = Timeout.InfiniteTimeSpan }, McpEgress.CreateClient(), includeMutation ? HttpTaskTrust.CreateClient() : null));
        services.AddSingleton<McpConnector>();
        services.AddSingleton(_ => ProviderCredentialVault.Load());
        services.AddScoped<McpConnectionResolver>();
        services.AddSingleton(_ => new McpClientCredentialsTokenClient(McpEgress.CreateClient()));
        services.AddSingleton(_ => new McpOAuthTokenEndpoint(McpEgress.CreateClient()));
        services.AddSingleton<McpRefreshStore>();
        services.AddKeyedScoped<IToolInvoker, RegisteredMcpToolInvoker>(McpRegistry.Handler);
        Register(ConnectorRoute.FromEnvironment("orders.http-lookup.v1", "/lookup", false));
        Register(ConnectorRoute.FromEnvironment("orders.mcp-lookup.v1", "/mcp", false, "lookup_order"));
        if (includeMutation)
        {
            Register(ConnectorRoute.FromEnvironment("orders.record-review.v1", "/record-review", true));
            services.AddScoped<HttpTaskOperationResolver>();
            services.AddKeyedSingleton(TaskSpec.HttpHandler, (_, _) => new McpClientCredentialsTokenClient(HttpTaskTrust.CreateClient()));
            services.AddKeyedScoped<IToolInvoker, HttpTaskToolInvoker>(TaskSpec.HttpHandler);
        }
        return services;

        void Register(ConnectorRoute route) => services.AddKeyedScoped<IToolInvoker>(route.Handler, (sp, _) =>
            new ExternalToolInvoker(route, sp.GetRequiredService<ConnectorTransport>(),
                sp.GetRequiredService<McpConnector>(), sp.GetRequiredService<ToolCallStore>(),
                sp.GetRequiredService<IRunJsonArtifacts>()));
    }
}
