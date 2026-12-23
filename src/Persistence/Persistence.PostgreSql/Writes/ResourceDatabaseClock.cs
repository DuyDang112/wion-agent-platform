using Microsoft.EntityFrameworkCore;

namespace WionAgent.Persistence.PostgreSql.Writes;

public static class ResourceDatabaseClock
{
    public static DateTimeOffset StatementTimestamp() =>
        throw new InvalidOperationException("Use in an EF query.");

    internal static void Configure(ModelBuilder model)
    {
        model.HasDbFunction(() => StatementTimestamp()).HasName("statement_timestamp").IsBuiltIn();
    }
}
