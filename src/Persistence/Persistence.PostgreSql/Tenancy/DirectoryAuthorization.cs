using Npgsql;

namespace WionAgent.Persistence.PostgreSql.Tenancy;

public static class DirectoryAuthorization
{
    public static async Task<bool> LockAdminAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid organization,
        Guid project,
        string subject,
        CancellationToken cancellationToken)
    {
        await using var gate = new NpgsqlCommand(
            "SELECT org FROM control.organizations WHERE org=@org FOR UPDATE", connection, transaction);
        gate.Parameters.AddWithValue("org", organization);
        if (await gate.ExecuteScalarAsync(cancellationToken) is null)
        {
            return false;
        }

        await using var command = new NpgsqlCommand("""
            SELECT EXISTS(SELECT 1 FROM control.org_members WHERE org=@org AND subject=@actor AND role='admin')
                OR (@project <> '00000000-0000-0000-0000-000000000000' AND EXISTS(
                    SELECT 1 FROM control.project_members WHERE org=@org AND project=@project AND subject=@actor AND role='admin'))
            """, connection, transaction);
        command.Parameters.AddWithValue("org", organization);
        command.Parameters.AddWithValue("project", project);
        command.Parameters.AddWithValue("actor", subject);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
