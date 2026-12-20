using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WionAgent.DurableDispatch.Worker;
using WionAgent.Runtime.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "dispatch");
builder.Services.AddHostedService<DurableDispatchService>();
await builder.Build().RunAsync();
