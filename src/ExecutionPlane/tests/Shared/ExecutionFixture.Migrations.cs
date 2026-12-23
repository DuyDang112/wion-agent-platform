using Npgsql;
using WionAgent.Persistence.Tests;

namespace WionAgent.Execution.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    private async Task VerifyOrMigrateAsync(CancellationToken ct)
    {
        var connection = Required("WION_TEST_ADMIN_CONNECTION");
        var database = new NpgsqlConnectionStringBuilder(connection).Database
            ?? throw new InvalidOperationException("Select the isolated test database explicitly.");
        var initialize = Environment.GetEnvironmentVariable("WION_TEST_INITIALIZE") == "true";
        var result = initialize
            ? await MigrationProcess.RunAsync(connection, ct, "migrate", "--database", database)
            : await MigrationProcess.RunAsync(connection, ct, "verify", "--database", database, "--expected", "managed");
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"Platform test migration failed: {result.Error}");
    }
}
