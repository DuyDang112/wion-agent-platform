using Microsoft.EntityFrameworkCore;

namespace WionAgent.Persistence.PostgreSql.Reads;

public static class PostgresJsonText
{
    public static string ToJsonb(string text) => throw new InvalidOperationException("Use in an EF query.");

    public static string? ReadProperty(
        string jsonb,
        string property) => throw new InvalidOperationException("Use in an EF query.");

    public static int? ToInteger(string? value) => throw new InvalidOperationException("Use in an EF query.");

    internal static void Configure(ModelBuilder model)
    {
        // Historical MCP JSON is stored as text. Cast for the projection without rewriting it.
        // PostgreSQL supports the integer input function as a cast from text.
        model.HasDbFunction(() => ToInteger(default)).HasName("int4").IsBuiltIn();

        model.HasDbFunction(() => ToJsonb(default!))
            .HasName("jsonb")
            .IsBuiltIn();
        model.HasDbFunction(() => ReadProperty(default!, default!))
            .HasName("jsonb_extract_path_text")
            .IsBuiltIn();
    }
}
