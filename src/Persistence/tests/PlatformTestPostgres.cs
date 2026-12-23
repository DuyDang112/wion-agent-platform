using System.Security.Cryptography;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace WionAgent.Persistence.Tests;

public sealed class PlatformTestPostgres : IAsyncLifetime
{
    private readonly string controlPassword = NewSecret();

    private readonly string runtimePassword = NewSecret();

    private PostgreSqlContainer? container;

    public static bool Enabled => Environment.GetEnvironmentVariable("WION_TEST_CONTROL_P1") == "true";

    internal static string Root
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "WionAgent.sln")))
                {
                    return dir.FullName;
                }
            }

            throw new DirectoryNotFoundException("Solution root not found.");
        }
    }

    public async Task InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var roles = new FileInfo(Path.Combine(Root, "deploy/postgres/provisioning/local-roles.sql"));
        const string script = "/tmp/wion-local-roles.sql";
        container = new PostgreSqlBuilder("postgres:17.4")
            .WithDatabase("wionfixture")
            .WithUsername("wion")
            .WithPassword(NewSecret())
            .WithEnvironment("WION_CONTROL_PASSWORD", controlPassword)
            .WithEnvironment("WION_RUNTIME_PASSWORD", runtimePassword)
            .WithResourceMapping(roles, new FileInfo(script))
            .Build();

        await container.StartAsync(deadline.Token);
        var provisioning = await container.ExecAsync(
            ["psql", "-X", "-U", "wion", "-d", "wionfixture", "-f", script],
            deadline.Token);
        Assert.Equal(0, provisioning.ExitCode);
    }

    internal async Task<PlatformTestDatabase> CreateEmptyAsync(CancellationToken cancellationToken)
    {
        var server = container?.GetConnectionString() ?? throw new InvalidOperationException("Start fixture first.");
        var database = $"wionp1_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(server);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand($"CREATE DATABASE {database}", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);

        var options = new NpgsqlConnectionStringBuilder(server)
        {
            Database = database,
            Timeout = 5,
            CommandTimeout = 15,
            MaxPoolSize = 1,
            Pooling = false
        };
        var owner = options.ConnectionString;
        options.Username = "wion_control";
        options.Password = controlPassword;
        options.Pooling = true;
        var control = options.ConnectionString;
        options.Username = "wion_runtime";
        options.Password = runtimePassword;
        return new PlatformTestDatabase(database, owner, control, options.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    internal static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
}

internal sealed record PlatformTestDatabase(
    string Name,
    string Owner,
    string Control,
    string Runtime)
{
    internal Task MigrateAsync(CancellationToken ct) =>
        RunAsync(ct, "migrate", "--database", Name);

    internal Task VerifyAsync(CancellationToken ct) =>
        RunAsync(ct, "verify", "--database", Name, "--expected", "managed");

    private async Task RunAsync(
        CancellationToken ct,
        params string[] arguments)
    {
        var result = await MigrationProcess.RunAsync(Owner, ct, arguments);
        Assert.True(result.ExitCode == 0, result.Error);
    }
}

public sealed class ControlP1FactAttribute : FactAttribute
{
    public ControlP1FactAttribute()
    {
        if (!PlatformTestPostgres.Enabled)
        {
            Skip = "Set WION_TEST_CONTROL_P1=true to run against disposable PostgreSQL.";
        }
    }
}
