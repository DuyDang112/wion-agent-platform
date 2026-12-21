using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WionAgent.Execution.TaskWorker;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

var builder = Host.CreateApplicationBuilder(args);
var options = TaskWorkerOptions.Load();
builder.Services.AddPostgreSqlTaskWorkerStore(PostgreSqlRegistration.ConnectionString, options.Pools);
builder.Services.AddTaskAdapters(options.Pools);
using var host = builder.Build();
await SharedTemporalWorkers.RunAsync(host, TaskWorkerComposition.WorkerGroups(host.Services, options));
