using Npgsql;
using Xunit;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

internal static class ControlComposeFixture
{
    internal static string SeedProject =>
        $"v1/organizations/{Required("WION_ORG_ID")}/projects/{Required("WION_PROJECT_ID")}";

    internal static AuthoringHarness OpenApi()
    {
        string[] roles = ["reader", "editor", "publisher", "operator", "platform-admin"];
        var tokens = roles.ToDictionary(
            role => role,
            role => Required($"WION_API_{role.Replace('-', '_').ToUpperInvariant()}_TOKEN"),
            StringComparer.Ordinal);
        return new AuthoringHarness(Required("WION_TEST_CONTROL_BASE_URL"), tokens);
    }

    internal static NpgsqlConnection AdminConnection() => new(Required("WION_TEST_ADMIN_CONNECTION"));

    internal static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Missing test setting {name}.");

    internal static async Task ExpireServiceAccountAsync(Guid org, Guid project, Guid id)
    {
        await using var connection = AdminConnection();
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            UPDATE control.service_accounts SET expires_at=clock_timestamp()-interval '1 second'
            WHERE org=@org AND project=@project AND id=@id
            """, connection);
        command.Parameters.AddWithValue("org", org);
        command.Parameters.AddWithValue("project", project);
        command.Parameters.AddWithValue("id", id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }
}
