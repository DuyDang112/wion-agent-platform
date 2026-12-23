using Microsoft.EntityFrameworkCore;

namespace WionAgent.Persistence.PostgreSql.Writes;

public sealed partial class ResourcesDbContext
{
    public Task<DateTimeOffset> ReadClockAsync(CancellationToken cancellationToken) =>
        Database.SqlQuery<DateTimeOffset>($"""SELECT clock_timestamp() AS "Value" """)
            .SingleAsync(cancellationToken);

    public async Task<ConsumedMcpOAuthState?> ConsumeMcpOAuthStateAsync(
        string hash,
        string actor,
        CancellationToken cancellationToken)
    {
        // EF ExecuteDelete does not return the deleted ciphertext and exact connection revision.
        var consumed = await Database.SqlQuery<ConsumedMcpOAuthState>($"""
            DELETE FROM execution.mcp_oauth_states
            WHERE org={Scope.OrganizationId} AND project={Scope.ProjectId} AND actor={actor}
                AND state_hash={hash} AND expires_at>statement_timestamp()
            RETURNING connection_id AS "ConnectionId",expected_revision AS "Revision",
                key_id AS "KeyId",encrypted AS "Encrypted"
            """).ToListAsync(cancellationToken);
        return consumed.SingleOrDefault();
    }
}

public sealed record ConsumedMcpOAuthState(
    Guid ConnectionId,
    long Revision,
    string KeyId,
    byte[] Encrypted);
