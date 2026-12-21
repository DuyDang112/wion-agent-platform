namespace WionAgent.Database.Migrations;

internal enum MigrationMode { Migrate, Verify, Adopt }

internal sealed record MigrationRequest(MigrationMode Mode, string Database, bool ExpectLegacy)
{
    private const string Legacy = "legacy-001-008";

    internal static MigrationRequest Parse(string[] args)
    {
        var (mode, database, legacy) = args switch
        {
            ["migrate", "--database", var db] => (MigrationMode.Migrate, db, false),
            ["verify", "--database", var db, "--expected", "managed"] => (MigrationMode.Verify, db, false),
            ["verify", "--database", var db, "--expected", Legacy] => (MigrationMode.Verify, db, true),
            ["adopt-baseline", "--database", var db, "--expected", Legacy, "--confirm"] =>
                (MigrationMode.Adopt, db, true),
            _ => throw new MigrationRejectedException("""
                Usage:
                  migrate --database <name>
                  verify --database <name> --expected <managed|legacy-001-008>
                  adopt-baseline --database <name> --expected legacy-001-008 --confirm
                """)
        };
        if (string.IsNullOrWhiteSpace(database) || database.Any(char.IsControl))
            throw new MigrationRejectedException("Provide an explicit platform database name.");
        return new(mode, database, legacy);
    }
}
