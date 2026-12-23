using System.Globalization;
using Npgsql;
using WionAgent.Persistence.PostgreSql;
using WionAgent.Platform.Provisioning;
using WionAgent.Runtime.Infrastructure;

var environment = ExecutionEnvironment.Load("operator", requireScope: true);
var connection = Environment.GetEnvironmentVariable("WION_ADMIN_CONNECTION")
    ?? throw new InvalidOperationException("Bootstrap requires WION_ADMIN_CONNECTION.");
var tokens = new[] { "agent", "task", "operator", "dispatch" }
    .ToDictionary(pool => pool, pool => Environment.GetEnvironmentVariable($"WION_{pool.ToUpperInvariant()}_TOKEN")
        ?? throw new InvalidOperationException($"Missing {pool} credential."));
using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
await using var admin = NpgsqlDataSource.Create(connection);
await PlatformSchema.RequireAsync(admin, deadline.Token);
decimal Amount(string key, decimal fallback) => Environment.GetEnvironmentVariable(key) is { } value
    ? decimal.Parse(value, CultureInfo.InvariantCulture) : fallback;
await DemoPublisher.SetupAsync(
    admin,
    environment.Scope,
    tokens,
    Amount("WION_ORG_BUDGET", 100m),
    Amount("WION_PROJECT_BUDGET", 50m),
    deadline.Token);
await new TenancyProvisioning(environment.Scope)
    .InitializeAsync(admin, tokens, deadline.Token);
Console.WriteLine("Tenant and immutable model profiles initialized.");
