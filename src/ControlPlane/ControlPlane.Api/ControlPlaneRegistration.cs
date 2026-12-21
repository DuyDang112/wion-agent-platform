using WionAgent.ControlPlane.Api.Security;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.ControlPlane.Api;

internal static class ControlPlaneRegistration
{
    internal static void AddControlPlane(this IServiceCollection services, IConfiguration config)
    {
        Access.Configure(services, config);
        var connection = config["WION_CONTROL_CONNECTION"] ?? throw new InvalidOperationException("Configure scoped WION_CONTROL_CONNECTION.");
        ProductionConfiguration.ValidateDatabase(connection);
        if (ProductionConfiguration.Enabled && (config["WION_AUTH_MODE"] != "oidc" || config.GetValue<bool>("WION_LEGACY_PROJECT_ROUTES")))
            throw new InvalidOperationException("Production API requires OIDC and scoped routes.");
        services.AddSingleton(_ => new ControlConnectionPool(connection));
        services.AddHostedService<ControlSchemaStartup>();
        services.AddScoped(sp => new ControlDatabase(sp.GetRequiredService<ControlConnectionPool>(),
            sp.GetRequiredService<ProjectScopeSelection>().Scope ?? throw new InvalidOperationException("Project scope not bound.")));
        services.AddScoped<OrganizationService>();
        services.AddScoped<DirectoryQueries>();
        services.AddScoped<MembershipService>();
        services.AddScoped<ProjectSettingsService>();
        services.AddScoped<ProjectRoles>();
        services.AddScoped<ServiceAccounts>();
        services.AddScoped<MonthlyBudgets>();
        services.AddSingleton(_ => ProviderCredentialVault.Load());
        services.AddScoped<OrganizationProviderService>();
        services.AddScoped<McpRegistryService>();
        services.AddScoped<McpRegistryQueries>();
        services.AddScoped<ConnectionCommands>();
        services.AddScoped<TaskRegistryCommands>();
        services.AddScoped<TaskRegistryQueries>();
        services.AddScoped<McpDiscovery>();
        services.AddSingleton(_ => new ConnectorTransport(McpEgress.CreateClient()));
        services.AddSingleton<McpConnector>();
        services.AddSingleton(_ => new McpClientCredentialsTokenClient(McpEgress.CreateClient()));
        services.AddSingleton(_ => new McpOAuthTokenEndpoint(McpEgress.CreateClient()));
        services.AddSingleton<McpRefreshStore>();
        services.AddScoped<McpOAuthService>();
        services.AddScoped<PlatformModelCatalog>();
        services.AddScoped<ModelEntitlements>();
        services.AddSingleton<BusinessCatalog>();
        services.AddSingleton<ExampleCatalog>();
        services.AddScoped<AuthoringCompiler>();
        services.AddScoped<PublishWorkflow>();
        services.AddScoped<SaveDraft>();
        services.AddScoped<DraftQueries>();
        services.AddScoped<RevokeDeployment>();
    }

    internal static void MapControlPlane(this WebApplication app)
    {
        var root = app.MapGroup("/v1").RequireAuthorization();
        OrganizationEndpoints.Map(root);
        var project = root.MapGroup("/organizations/{org:guid}/projects/{project:guid}");
        MapProject(project);
        ConsoleAccessEndpoints.Map(root, project);
        ProjectSettingsEndpoints.Map(project);
        GovernanceEndpoints.Map(project);
        ModelCatalogEndpoints.Map(root, project);
        McpRegistryEndpoints.Map(project);
        ConnectionEndpoints.Map(project);
        TaskRegistryEndpoints.Map(project);
        if (app.Configuration.GetValue<bool>("WION_LEGACY_PROJECT_ROUTES") && app.Configuration["WION_AUTH_MODE"] == "local")
            MapProject(root);
    }

    private static void MapProject(RouteGroupBuilder v1)
    {
        v1.AddEndpointFilter(async (ctx, next) =>
        {
            var db = ctx.HttpContext.RequestServices.GetRequiredService<ControlDatabase>();
            var ct = ctx.HttpContext.RequestAborted;
            await using (var c = await db.OpenAsync(ct))
            await using (var command = db.Command(c, null, "SELECT EXISTS(SELECT 1 FROM execution.projects WHERE org=@org AND project=@project AND active)"))
                if ((bool?)await command.ExecuteScalarAsync(ct) != true) return ApiResults.Error("project_inactive", 403);
            return await next(ctx);
        });
        AuthoringEndpoints.Map(v1); DraftEndpoints.Map(v1); CatalogEndpoints.Map(v1);
        DeploymentEndpoints.Map(v1); RunEndpoints.Map(v1); ApprovalEndpoints.Map(v1);
        ConversationEndpoints.Map(v1); ReconciliationEndpoints.Map(v1); AuditEndpoints.Map(v1); FinOpsEndpoints.Map(v1);
    }
}
