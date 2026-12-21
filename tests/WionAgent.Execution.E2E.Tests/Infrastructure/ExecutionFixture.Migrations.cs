using System.Diagnostics;
using Npgsql;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    private async Task VerifyOrMigrateAsync(CancellationToken ct)
    {
        var connection = Required("WION_TEST_ADMIN_CONNECTION");
        var database = new NpgsqlConnectionStringBuilder(connection).Database
            ?? throw new InvalidOperationException("Select the isolated test database explicitly.");
        var initialize = Environment.GetEnvironmentVariable("WION_TEST_INITIALIZE") == "true";
        var result = initialize
            ? await RunMigrationAsync(connection, ct, "migrate", "--database", database)
            : await RunMigrationAsync(connection, ct, "verify", "--database", database, "--expected", "managed");
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"Platform test migration failed: {result.Error}");
    }

    internal async Task<(int ExitCode, string Error)> RunMigrationAsync(
        string connection, CancellationToken ct, params string[] arguments)
    {
        var dll = Path.Combine(_root, "src/Persistence/Database.Migrations/bin", _configuration, "net10.0",
            "WionAgent.Database.Migrations.dll");
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(dll);
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment["WION_MIGRATION_CONNECTION"] = connection;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the platform migrator.");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
        await output;
        return (process.ExitCode, await error);
    }

    internal string RepositoryRoot => _root;
}
