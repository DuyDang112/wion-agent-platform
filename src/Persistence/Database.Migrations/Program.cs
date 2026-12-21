using Npgsql;
using WionAgent.Database.Migrations;

try
{
    var request = MigrationRequest.Parse(args);
    var secret = Environment.GetEnvironmentVariable("WION_MIGRATION_CONNECTION");
    if (string.IsNullOrWhiteSpace(secret))
        throw new MigrationRejectedException("Set WION_MIGRATION_CONNECTION for the deployment job.");

    var config = new NpgsqlConnectionStringBuilder(secret)
    {
        Pooling = false,
        Multiplexing = false,
        Timeout = 5,
        CommandTimeout = 30,
        IncludeErrorDetail = false
    };
    if (config.Database != request.Database)
        throw new MigrationRejectedException("The explicitly selected database does not match the migration connection.");

    using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        deadline.Cancel();
    };
    await using var connection = new NpgsqlConnection(config.ConnectionString);
    await connection.OpenAsync(deadline.Token);
    await new MigrationRunner(connection).RunAsync(request, deadline.Token);
    Console.WriteLine($"Platform database {request.Database} passed {args[0]}.");
    return 0;
}
catch (MigrationRejectedException ex)
{
    Console.Error.WriteLine(ex.Message);
}
catch (PostgresException ex)
{
    Console.Error.WriteLine($"PostgreSQL rejected the migration operation (SQLSTATE {ex.SqlState}).");
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Platform migration was canceled or reached its deadline.");
}
catch (ArgumentException)
{
    Console.Error.WriteLine("Platform migration connection configuration is invalid.");
}
catch (NpgsqlException)
{
    Console.Error.WriteLine("Platform migration database connection or operation failed.");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Platform migration failed ({ex.GetType().Name}).");
}
return 1;
