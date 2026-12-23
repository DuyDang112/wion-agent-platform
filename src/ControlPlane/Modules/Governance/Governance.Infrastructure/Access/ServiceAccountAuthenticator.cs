using System.Security.Cryptography;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.ControlPlane.Governance.Infrastructure;

public sealed record AuthenticatedServiceAccount(
    long Revision,
    string[] Permissions);

public sealed class ServiceAccountAuthenticator(NpgsqlDataSource source)
{
    public async Task<AuthenticatedServiceAccount?> AuthenticateAsync(
        ProjectScope scope,
        Guid accountId,
        string token,
        CancellationToken cancellationToken)
    {
        await using var connection = await ScopedPostgresConnection.OpenAsync(source, scope, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT s.token_hash,r.permissions,s.revision FROM control.service_accounts s JOIN control.project_roles r
            ON r.org=s.org AND r.project=s.project AND r.id=s.role_id
            JOIN execution.projects p ON p.org=s.org AND p.project=s.project
            WHERE s.org=@org AND s.project=@project AND s.id=@id AND s.enabled AND p.active AND s.expires_at>clock_timestamp()
            """, connection);
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("project", scope.ProjectId);
        command.Parameters.AddWithValue("id", accountId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) ||
            !CryptographicOperations.FixedTimeEquals(reader.GetFieldValue<byte[]>(0), ServiceAccountTokens.Hash(token)))
        {
            return null;
        }

        return new AuthenticatedServiceAccount(reader.GetInt64(2), reader.GetFieldValue<string[]>(1));
    }
}
