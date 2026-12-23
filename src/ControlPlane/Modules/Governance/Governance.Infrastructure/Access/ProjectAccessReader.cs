using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.ControlPlane.Governance.Infrastructure;

public sealed record ProjectAccess(
    string? OrgRole,
    string? ProjectRole,
    string[] Permissions)
{
    public bool Visible => OrgRole is not null || ProjectRole is not null || Permissions.Length > 0;
}

public sealed class ProjectAccessReader(NpgsqlDataSource source)
{
    public async Task<ProjectAccess> ResolveAsync(
        ProjectScope scope,
        string subject,
        CancellationToken cancellationToken)
    {
        await using var connection = await ScopedPostgresConnection.OpenAsync(source, scope, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT COALESCE((SELECT role FROM control.org_members WHERE org=@org AND subject=@actor),
                       CASE WHEN EXISTS(SELECT 1 FROM control.project_members WHERE org=@org AND subject=@actor) OR control.has_custom_membership(@org,@project,@actor)
                       THEN 'member' END),
                   (SELECT role FROM control.project_members WHERE org=@org AND project=@project AND subject=@actor),
                   (SELECT r.permissions FROM control.role_bindings b JOIN control.project_roles r
                    ON r.org=b.org AND r.project=b.project AND r.id=b.role_id
                    WHERE b.org=@org AND b.project=@project AND b.subject=@actor)
            """, connection);
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("project", scope.ProjectId);
        command.Parameters.AddWithValue("actor", subject);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new ProjectAccess(
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? [] : reader.GetFieldValue<string[]>(2));
    }

    public async Task<bool> IsActiveAsync(
        ProjectScope scope,
        CancellationToken cancellationToken)
    {
        await using var connection = await ScopedPostgresConnection.OpenAsync(source, scope, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS(SELECT 1 FROM execution.projects WHERE org=@org AND project=@project AND active)
            """, connection);
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("project", scope.ProjectId);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }
}
