using Npgsql;
using System.Diagnostics;
using System.Security.Cryptography;
using Testcontainers.PostgreSql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.Tests;
using Xunit;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

public sealed class ControlHostFixture : IAsyncLifetime
{
    private const string Database = "wion_control_p0";
    private readonly string runtimePassword = NewSecret();
    private readonly string controlPassword = NewSecret();

    private readonly string artifactKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private readonly string credentialKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private readonly Dictionary<string, string> workerTokens = new(StringComparer.Ordinal)
    {
        ["WION_AGENT_TOKEN"] = NewSecret(),
        ["WION_TASK_TOKEN"] = NewSecret(),
        ["WION_OPERATOR_TOKEN"] = NewSecret(),
        ["WION_DISPATCH_TOKEN"] = NewSecret()
    };
    private readonly Dictionary<string, string> apiTokens = new[] { "reader", "editor", "publisher", "operator", "platform-admin" }
        .ToDictionary(role => role, _ => NewSecret(), StringComparer.Ordinal);
    private PostgreSqlContainer? postgres;

    internal static bool Enabled =>
        Environment.GetEnvironmentVariable("WION_TEST_CONTROL_P0") == "true";

    internal ProjectScope Scope
    {
        get;
    } = new(
        Guid.Parse("10000000-0000-4000-8000-000000000001"),
        Guid.Parse("10000000-0000-4000-8000-000000000002"));

    internal string ProjectPath => $"v1/organizations/{Scope.OrganizationId}/projects/{Scope.ProjectId}";

    internal string RuntimeConnection => ScopedConnection("wion_runtime", runtimePassword);

    public async Task InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = deadline.Token;
        var roles = Path.Combine(RepositoryRoot().FullName, "deploy/postgres/provisioning/local-roles.sql");
        postgres = new PostgreSqlBuilder("postgres:17.4")
            .WithDatabase(Database)
            .WithUsername("wion")
            .WithPassword(NewSecret())
            .WithEnvironment("WION_RUNTIME_PASSWORD", runtimePassword)
            .WithEnvironment("WION_CONTROL_PASSWORD", controlPassword)
            .WithResourceMapping(new FileInfo(roles), new FileInfo("/tmp/wion-local-roles.sql"))
            .Build();

        await postgres.StartAsync(ct);
        var roleSetup = await postgres.ExecAsync(
            ["psql", "-X", "-U", "wion", "-d", Database, "-f", "/tmp/wion-local-roles.sql"], ct);
        Assert.Equal(0, roleSetup.ExitCode);

        await RunMigrationAsync(ct, "migrate", "--database", Database);
        await RunMigrationAsync(ct, "verify", "--database", Database, "--expected", "managed");
        await RunProvisioningAsync(ct);
    }

    internal async Task RunProvisioningAsync(CancellationToken cancellationToken)
    {
        var environment = new Dictionary<string, string>(workerTokens)
        {
            ["WION_ADMIN_CONNECTION"] = postgres!.GetConnectionString(),
            ["WION_BOOTSTRAP_LOCAL_MEMBERS"] = "true",
            ["WION_ORG_ID"] = Scope.OrganizationId.ToString(),
            ["WION_PROJECT_ID"] = Scope.ProjectId.ToString(),
            ["WION_WORKER_SHARD_COUNT"] = "1"
        };
        var binary = OutputBinary("deploy/Platform.Provisioning", "WionAgent.Platform.Provisioning.dll");
        await using var provisioning = StartHost(binary, environment);
        await provisioning.WaitForExitAsync(cancellationToken);
    }

    public async Task DisposeAsync()
    {
        if (postgres is not null)
        {
            await postgres.DisposeAsync();
        }
    }

    internal async Task<AuthoringHarness> OpenApiAsync(
        bool metrics = false,
        string? binary = null)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
            ["WION_AUTH_MODE"] = "local",
            ["WION_SWAGGER_ENABLED"] = "true",
            ["WION_OPERATOR_TOKEN"] = workerTokens["WION_OPERATOR_TOKEN"],
            ["WION_CONNECTION"] = RuntimeConnection,
            ["WION_CONTROL_CONNECTION"] = ScopedConnection("wion_control", controlPassword),
            ["WION_ARTIFACT_KEY_ID"] = "control-p0",
            ["WION_ARTIFACT_KEY_BASE64"] = artifactKey,
            ["WION_CREDENTIAL_KEY_ID"] = "control-p0",
            ["WION_CREDENTIAL_KEY_BASE64"] = credentialKey,
            ["WION_METRICS_ENABLED"] = metrics ? "true" : "false"
        };
        foreach (var (role, token) in apiTokens)
        {
            environment.Add($"WION_API_{role.Replace('-', '_').ToUpperInvariant()}_TOKEN", token);
        }

        var apiBinary = binary ?? OutputBinary("src/ControlPlane/ControlPlane.Host", "WionAgent.ControlPlane.Host.dll");
        var host = StartHost(apiBinary, environment);
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var address = await host.WaitForAddressAsync(deadline.Token);
            return new AuthoringHarness(address.AbsoluteUri, apiTokens, host);
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
    }

    private async Task RunMigrationAsync(
        CancellationToken ct,
        params string[] arguments)
    {
        var result = await MigrationProcess.RunAsync(postgres!.GetConnectionString(), ct, arguments);
        Assert.True(result.ExitCode == 0, result.Error);
    }

    private string ScopedConnection(string username, string password) =>
        new NpgsqlConnectionStringBuilder(postgres!.GetConnectionString())
        {
            Username = username,
            Password = password,
            Timeout = 5,
            CommandTimeout = 5
        }.ConnectionString;

    private static string OutputBinary(
        string projectDirectory,
        string assemblyFile)
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        return Path.Combine(
            RepositoryRoot().FullName,
            projectDirectory,
            "bin",
            output.Parent!.Name,
            output.Name,
            assemblyFile);
    }

    private static ControlHostProcess StartHost(
        string binary,
        IReadOnlyDictionary<string, string> environment)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(binary)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(binary);
        start.Environment.Clear();
        foreach (var (key, value) in environment)
        {
            start.Environment.Add(key, value);
        }

        return new ControlHostProcess(start);
    }

    private static DirectoryInfo RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "WionAgent.sln")))
            {
                return directory;
            }
        }

        throw new DirectoryNotFoundException("Solution root not found.");
    }

    private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
}
