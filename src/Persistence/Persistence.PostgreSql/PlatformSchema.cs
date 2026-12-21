using Npgsql;

namespace WionAgent.Persistence.PostgreSql;

public static class PlatformSchema
{
    // This release accepts exactly the baseline migration history. Future releases declare their own window.
    public const string BaselineMigration = "20261221081947_InitialPlatformBaseline";
    private const string BaselineProductVersion = "10.0.16";

    public static async Task<bool> IsCompatibleAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await using var connection = await source.OpenConnectionAsync(deadline.Token);
            await using var command = new NpgsqlCommand("""
                SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" LIMIT 2
                """, connection);
            await using var rows = await command.ExecuteReaderAsync(deadline.Token);
            return await rows.ReadAsync(deadline.Token)
                && rows.GetString(0) == BaselineMigration
                && rows.GetString(1) == BaselineProductVersion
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
