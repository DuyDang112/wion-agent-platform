using Npgsql;
using Respawn.Graph;
using Respawn;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

internal sealed class ControlTestDatabase(PlatformTestDatabase database)
{
    private readonly Dictionary<string, string> workerTokens = new[] { "agent", "task", "operator", "dispatch" }
        .ToDictionary(pool => pool, _ => PlatformTestPostgres.NewSecret(), StringComparer.Ordinal);

    internal static ProjectScope A1 => new(
        Guid.Parse("10000000-0000-4000-8000-000000000001"),
        Guid.Parse("10000000-0000-4000-8000-000000000002"));

    internal static ProjectScope A2 => new(A1.OrganizationId, Guid.Parse("10000000-0000-4000-8000-000000000003"));

    internal static ProjectScope B => new(
        Guid.Parse("20000000-0000-4000-8000-000000000001"),
        Guid.Parse("20000000-0000-4000-8000-000000000002"));

    internal static Guid DraftId => Guid.Parse("10000000-0000-4000-8000-000000000010");

    internal static Dictionary<string, string> CreateRoleTokens() =>
        new[] { "platform-admin", "editor", "reader", "publisher", "operator" }
            .ToDictionary(role => role, _ => PlatformTestPostgres.NewSecret(), StringComparer.Ordinal);

    internal static string DraftRoute(ProjectScope scope) =>
        $"/v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}/drafts/{DraftId}";

    internal ExecutionEnvironment WorkerEnvironment(
        string pool,
        ProjectScope scope) => new(scope, pool, "control-fixture", workerTokens[pool]);

    internal ControlHostFactory OpenHost(IReadOnlyDictionary<string, string> tokens) =>
        new(database, tokens, workerTokens["operator"]);

    internal async Task PrepareAsync(CancellationToken ct)
    {
        await database.MigrateAsync(ct);
        await database.VerifyAsync(ct);
        await ResetDraftsAsync(ct);

        await SeedDirectoryAsync(ct);
        await SeedDraftsAsync(ct);
    }

    private async Task SeedDirectoryAsync(CancellationToken ct)
    {
        await using var admin = NpgsqlDataSource.Create(database.Owner);
        foreach (var scope in new[] { A1, A2, B })
        {
            await DemoPublisher.SetupAsync(admin, scope, workerTokens, 10m, 5m, ct);
        }

        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        foreach (var scope in new[] { A1, A2, B })
        {
            await using var seed = new NpgsqlCommand("""
                INSERT INTO control.org_members(org,subject,role)
                VALUES(@org,'local:platform-admin','admin') ON CONFLICT DO NOTHING;
                INSERT INTO control.project_directory(org,project,name) VALUES(@org,@project,'Fixture');
                INSERT INTO control.project_members(org,project,subject,role) VALUES(@org,@project,'local:editor','editor');
                """, connection, transaction);
            seed.Parameters.AddWithValue("org", scope.OrganizationId);
            seed.Parameters.AddWithValue("project", scope.ProjectId);
            await seed.ExecuteNonQueryAsync(ct);
        }

        await using var roles = new NpgsqlCommand("""
            INSERT INTO control.project_members(org,project,subject,role)
            VALUES (@org,@project,'local:reader','reader'),
                   (@org,@project,'local:publisher','publisher'),
                   (@org,@project,'local:operator','operator')
            """, connection, transaction);
        roles.Parameters.AddWithValue("org", A1.OrganizationId);
        roles.Parameters.AddWithValue("project", A1.ProjectId);
        await roles.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
    }

    internal async Task SeedDraftsAsync(CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(ct);
        foreach (var (scope, name) in new[] { (A1, "A1"), (A2, "A2"), (B, "B") })
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO control.drafts(org,project,id,kind,name,body)
                VALUES(@org,@project,@id,'agent',@name,'{}')
                """, connection);
            command.Parameters.AddWithValue("org", scope.OrganizationId);
            command.Parameters.AddWithValue("project", scope.ProjectId);
            command.Parameters.AddWithValue("id", DraftId);
            command.Parameters.AddWithValue("name", name);
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    internal async Task ResetDraftsAsync(CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(ct);
        var respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["control"],
            TablesToInclude = [new Table("control", "drafts")]
        }).WaitAsync(ct);
        await respawner.ResetAsync(connection).WaitAsync(ct);
    }
}
