using NpgsqlTypes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record OrganizationProviderChange(long ExpectedRevision, bool Enabled, string? ApiKey)
{
    public override string ToString() => $"Provider change revision={ExpectedRevision}; secret=[redacted]";
}
public sealed record OrganizationProviderInfo(string Provider, long Revision, bool Enabled, bool HasCredential);

internal sealed class OrganizationProviderService(ControlConnectionPool pool, ProviderCredentialVault vault)
{
    internal async Task<IResult> ListAsync(Guid org, CancellationToken ct)
    {
        await using var c = await pool.OpenAsync(org, Guid.Empty, ct);
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT provider,revision,enabled,encrypted IS NOT NULL
            FROM execution.organization_model_providers WHERE org=@org ORDER BY provider
            """, ("org", org));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        List<OrganizationProviderInfo> result = [];
        while (await row.ReadAsync(ct))
            result.Add(new(row.GetString(0), row.GetInt64(1), row.GetBoolean(2), row.GetBoolean(3)));
        return Results.Ok(result);
    }

    internal async Task<IResult> SetAsync(Guid org, string provider, OrganizationProviderChange request, string actor, CancellationToken ct)
    {
        if (!OrganizationProviderCredentials.Supported(provider) || request.ExpectedRevision is < 0 or long.MaxValue ||
            (request.Enabled && provider != "mock") != (request.ApiKey is not null) ||
            request.ApiKey is { } key && (key.Length is < 1 or > 4096 || key.Any(c => c <= 32 || c >= 127)))
            return ApiResults.Invalid();
        if (request.ApiKey is not null && !vault.Available) return ApiResults.Error("credential_key_unavailable", 503);
        await using var c = await pool.OpenAsync(org, Guid.Empty, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, Guid.Empty, actor, ct)) return ApiResults.Error("admin_required", 403);
        var next = request.ExpectedRevision + 1;
        var encrypted = request.ApiKey is null ? null : vault.EncryptBound(
            OrganizationProviderCredentials.Aad(org, provider, next, vault.KeyId), request.ApiKey);
        var sql = request.ExpectedRevision == 0 ? """
            INSERT INTO execution.organization_model_providers(org,provider,enabled,revision,key_id,encrypted)
            VALUES(@org,@provider,@enabled,@next,@key,@body) ON CONFLICT DO NOTHING
            """ : """
            UPDATE execution.organization_model_providers SET enabled=@enabled,revision=@next,key_id=@key,
                encrypted=@body,updated_at=clock_timestamp()
            WHERE org=@org AND provider=@provider AND revision=@expected
            """;
        await using var cmd = DirectorySql.Command(c, tx, sql, ("org", org), ("provider", provider),
            ("enabled", request.Enabled), ("next", next), ("key", vault.KeyId), ("expected", request.ExpectedRevision));
        cmd.Parameters.Add("body", NpgsqlDbType.Bytea).Value = (object?)encrypted ?? DBNull.Value;
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return ApiResults.Conflict();
        await DirectorySql.AuditAsync(c, tx, org, Guid.Empty, actor, "organization.provider.changed", org, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
