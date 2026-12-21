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
        var dll = Path.Combine(_root, "src/Persistence/Database.Migrations/bin", _configuration, "net10.0",
            "WionAgent.Database.Migrations.dll");
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { dll, initialize ? "migrate" : "verify", "--database", database })
            start.ArgumentList.Add(argument);
        if (!initialize)
        {
            start.ArgumentList.Add("--expected");
            start.ArgumentList.Add("managed");
        }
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
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Platform test migration failed: {await error}");
        await error;
    }
}
