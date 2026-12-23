using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Persistence.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class P1PlatformCollection : ICollectionFixture<PlatformTestPostgres>
{
    public const string Name = "P1 platform PostgreSQL";
}

internal static class P1PlatformFixture
{
    internal static ProjectScope A1 => new(
        Guid.Parse("10000000-0000-4000-8000-000000000001"),
        Guid.Parse("10000000-0000-4000-8000-000000000002"));

    internal static ProjectScope A2 => A1 with { ProjectId = Guid.Parse("10000000-0000-4000-8000-000000000003") };

    internal static ProjectScope B => new(
        Guid.Parse("20000000-0000-4000-8000-000000000001"),
        Guid.Parse("20000000-0000-4000-8000-000000000002"));

    internal static Guid DraftId => Guid.Parse("10000000-0000-4000-8000-000000000010");

    internal static async Task SeedDraftAsync(
        PlatformTestDatabase database,
        ProjectScope scope,
        string name,
        CancellationToken ct)
    {
        await using var owner = new NpgsqlConnection(database.Owner);
        await owner.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            INSERT INTO execution.projects(org,project) VALUES(@org,@project) ON CONFLICT DO NOTHING;
            INSERT INTO control.drafts(org,project,id,kind,name,body,revision)
            VALUES(@org,@project,@id,'agent',@name,'{ "synthetic": true }',7)
            """, owner);
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("project", scope.ProjectId);
        command.Parameters.AddWithValue("id", DraftId);
        command.Parameters.AddWithValue("name", name);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal static async Task SeedPublishedAsync(
        PlatformTestDatabase database,
        CancellationToken ct)
    {
        await using var owner = NpgsqlDataSource.Create(database.Owner);
        var pools = new[] { "agent", "task", "operator", "dispatch" }
            .ToDictionary(pool => pool, _ => PlatformTestPostgres.NewSecret(), StringComparer.Ordinal);
        await DemoPublisher.SetupAsync(owner, A1, pools, 10m, 5m, ct);
    }
}
