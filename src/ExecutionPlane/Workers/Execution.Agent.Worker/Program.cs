using Npgsql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Temporalio.Worker;
using WionAgent.Execution.Agent.Worker;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.MAF;
using WionAgent.Runtime.Models;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "agent");
builder.Services.AddScoped(sp => new MafRuntimeOptions(sp.GetRequiredService<ExecutionEnvironment>().Scope, "mock", ModelAdapterDefaults.MockModelName) { AllowPublishedRoutes = true });
builder.Services.AddSingleton(new OpenAiProviderOptions(Environment.GetEnvironmentVariable("WION_ENABLE_OPENAI") == "true"));
builder.Services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    UseCookies = false,
    UseProxy = false,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    MaxConnectionsPerServer = 8
})
{ Timeout = TimeSpan.FromSeconds(15) });
builder.Services.AddScoped<OrganizationProviderCredentials>();
builder.Services.AddScoped<AdditionalChatProvider>();
builder.Services.AddScoped<MockModelProvider>();
builder.Services.AddScoped<OpenAiChatProvider>();
builder.Services.AddScoped<IModelProvider, ProviderRouter>();
builder.Services.AddRegisteredConnectors(includeMutation: false);
builder.Services.AddWionAgentModelRuntime();
builder.Services.AddWionAgentMafRuntime();
using var host = builder.Build();
_ = host.Services.GetRequiredService<ProviderCredentialVault>();
var dynamicActivities = new DynamicAgentActivities(host.Services.GetRequiredService<IServiceScopeFactory>());
var identity = host.Services.GetRequiredService<ExecutionHostIdentity>();
var db = host.Services.GetRequiredService<NpgsqlDataSource>();
await SharedTemporalWorkers.RunAsync(host, new TemporalWorkerGroup("agent", ct => identity.DiscoverAsync(db, ct),
    project => [new TemporalWorkerOptions(ExecutionTopology.Queue(project, ExecutionTopology.AgentQueue))
    { MaxConcurrentActivities = 4, GracefulShutdownTimeout = TimeSpan.FromSeconds(30) }.AddActivity(dynamicActivities.ExecuteAsync)]));
