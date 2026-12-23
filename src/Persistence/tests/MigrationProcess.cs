using System.Diagnostics;

namespace WionAgent.Persistence.Tests;

internal static class MigrationProcess
{
    internal static async Task<(int ExitCode, string Error)> RunAsync(
        string connection,
        CancellationToken cancellationToken,
        params string[] arguments)
    {
        var testDirectory = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = testDirectory.Parent!.Name;
        var root = LocateRoot(testDirectory);
        var dll = Path.Combine(
            root.FullName,
            "src/Persistence/Database.Migrations/bin",
            configuration,
            "net10.0",
            "WionAgent.Database.Migrations.dll");
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(dll);
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["WION_MIGRATION_CONNECTION"] = connection;
        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Could not start the platform migrator.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw;
        }

        await output;
        return (process.ExitCode, await error);
    }

    private static DirectoryInfo LocateRoot(DirectoryInfo start)
    {
        for (var directory = start; directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "WionAgent.sln")))
            {
                return directory;
            }
        }

        throw new DirectoryNotFoundException("Solution root not found.");
    }
}
