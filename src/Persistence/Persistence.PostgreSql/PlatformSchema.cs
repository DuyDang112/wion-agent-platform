using Npgsql;

namespace WionAgent.Persistence.PostgreSql;

public static class PlatformSchema
{
    public const string BaselineMigration = "20261221081947_InitialPlatformBaseline";
    private const string ParallelActivationsMigration = "20261222023523_ParallelActivations";
    private const string ProductVersion = "10.0.16";

    public static async Task<bool> IsCompatibleAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await using var connection = await source.OpenConnectionAsync(deadline.Token);
            await using var command = new NpgsqlCommand("""
                SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory"
                ORDER BY "MigrationId" COLLATE "C" LIMIT 3
                """, connection);
            await using var rows = await command.ExecuteReaderAsync(deadline.Token);
            return await rows.ReadAsync(deadline.Token)
                && rows.GetString(0) == BaselineMigration
                && rows.GetString(1) == ProductVersion
                && await rows.ReadAsync(deadline.Token)
                && rows.GetString(0) == ParallelActivationsMigration
                && rows.GetString(1) == ProductVersion
                && !await rows.ReadAsync(deadline.Token);
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException or OperationCanceledException)
        {
            return false;
        }
    }

    public static async Task RequireAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        if (!await IsCompatibleAsync(source, ct))
            throw new InvalidOperationException("Platform schema is missing or incompatible. Run the platform migration job.");
    }
}
