using WionAgent.Runtime.Infrastructure.Dynamic;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WionAgent.BuildingBlocks.Application;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

public static class PostgreSqlRegistration
{
    public static IServiceCollection AddPostgreSqlExecutionStore(this IServiceCollection services, string connectionString, string pool)
    {
        ProductionConfiguration.ValidateHost(pool);
        services.AddSingleton(_ => new ExecutionHostIdentity(ExecutionEnvironment.Load(pool)));
        return AddExecutionServices(services, connectionString, pool != "operator", (_, sp) =>
            sp.GetRequiredService<ExecutionHostIdentity>());
    }

    public static IServiceCollection AddPostgreSqlTaskWorkerStore(this IServiceCollection services,
        string connectionString, IReadOnlyList<string> pools)
    {
        foreach (var pool in pools)
        {
            if (pool is not ("workflow" or "activity" or "tool"))
                throw new InvalidOperationException("Invalid Task Worker pool.");
            ProductionConfiguration.ValidateHost(pool);
            services.AddKeyedSingleton(pool, (_, _) => new ExecutionHostIdentity(ExecutionEnvironment.Load(pool)));
        }
        services.AddScoped<IPinnedTaskReader, PinnedTaskReader>();
        return AddExecutionServices(services, connectionString, true, (selection, sp) =>
            sp.GetRequiredKeyedService<ExecutionHostIdentity>(
                selection.Pool ?? throw new InvalidOperationException("Activity pool not bound.")));
    }

    private static IServiceCollection AddExecutionServices(IServiceCollection services, string connectionString, bool worker,
        Func<ProjectScopeSelection, IServiceProvider, ExecutionHostIdentity> resolveIdentity)
    {
        ProductionConfiguration.ValidateDatabase(connectionString);
        var config = new NpgsqlConnectionStringBuilder(connectionString);
        if (config.NoResetOnClose || config.Multiplexing) throw new InvalidOperationException("Scoped connections require reset and no multiplexing.");
        services.AddSingleton(_ => NpgsqlDataSource.Create(config.ConnectionString));
        if (worker) services.AddHostedService<WorkerOperationsProbe>();
        services.AddScoped<ProjectScopeSelection>();
        services.AddScoped(sp =>
        {
            var selection = sp.GetRequiredService<ProjectScopeSelection>();
            var host = resolveIdentity(selection, sp);
            var scope = selection.Scope
                ?? (host.Dedicated ? host.Identity.Scope : throw new InvalidOperationException("Project scope not bound."));
            if (selection.Pool is { } pool && pool != host.Identity.Pool || host.Dedicated && scope != host.Identity.Scope)
                throw new InvalidOperationException("Execution identity does not match scope binding.");
            return host.Identity with { Scope = scope };
        });
        services.AddSingleton(_ => ArtifactCrypto.Load());
        services.AddSingleton<PublishedSnapshotCache>();
        services.AddScoped<PublishedCatalog>();
        services.AddScoped<IPublishedExecutionReader>(sp => sp.GetRequiredService<PublishedCatalog>());
        services.AddScoped<RunActivityAuthorizer>();
        services.AddScoped<IRunActivityAuthorizer>(sp => sp.GetRequiredService<RunActivityAuthorizer>());
        services.AddScoped<PostgresRunStore>();
        services.AddScoped<DynamicPlanReader>();
        services.AddScoped<GraphControlExecutor>();
        services.AddScoped<ApprovalNodeExecutor>();
        services.AddScoped<ApprovalCommandStore>();
        services.AddScoped<DynamicStepPreparation>();
        services.AddScoped<DynamicStepJournal>();
        services.AddScoped<DynamicNodeExecutor>();
        services.AddScoped<DynamicRunFinalizer>();
        services.AddScoped<StepProjectionReader>();
        services.AddScoped<IWorkflowAdmissionReader>(sp => sp.GetRequiredService<PostgresRunStore>());
        services.AddScoped<IRunJsonArtifacts, PostgresJsonArtifacts>();
        services.AddScoped<IPinnedAgentExecutionReader, PinnedAgentExecutionReader>();
        services.AddScoped<IAgentContextReader, PostgresAgentContextReader>();
        services.AddScoped<ConversationStore>();
        services.AddScoped<IModelCallStore, PostgresModelCallStore>();
        services.AddScoped<IModelCostPlanner, PinnedModelCostPlanner>();
        services.AddScoped<PostgresOutbox>();
        services.AddScoped<ReconciliationStore>();
        services.AddScoped<ProjectOperationsReader>();
        services.AddScoped<ToolCallStore>();
        services.AddScoped<ToolCallProjectionReader>();
        services.AddScoped<ToolReconciliationStore>();
        services.AddSingleton<IJsonSchemaValidator, BoundedJsonSchemaValidator>();
        services.AddKeyedScoped<IExecutionPolicy>("wionagent:model", (sp, _) => new PinnedCapabilityExecutionPolicy(sp.GetRequiredService<RunActivityAuthorizer>(), sp.GetRequiredService<PublishedCatalog>(), true));
        services.AddKeyedScoped<IExecutionPolicy>("wionagent:tool", (sp, _) => new PinnedCapabilityExecutionPolicy(sp.GetRequiredService<RunActivityAuthorizer>(), sp.GetRequiredService<PublishedCatalog>(), false));
        return services;
    }
    public static string ConnectionString => Environment.GetEnvironmentVariable("WION_CONNECTION")
        ?? "Host=localhost;Port=5432;Database=wionagent;Username=wion_runtime;Password=wion-runtime-local;Maximum Pool Size=16;Timeout=5;Command Timeout=5";
}
