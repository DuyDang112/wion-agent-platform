using System.Text;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Infrastructure;

public sealed record OrganizationProviderCredential(bool Enabled, string? ApiKey)
{
    public override string ToString() => $"Provider credential enabled={Enabled}; secret=[redacted]";
}

public sealed class OrganizationProviderCredentials(NpgsqlDataSource db, ProviderCredentialVault vault)
{
    public static bool Supported(string provider) => provider is "mock" or "openai" or "anthropic" or "local";
    public static byte[] Aad(Guid org, string provider, long revision, string keyId) =>
        Encoding.UTF8.GetBytes($"wion:org-provider:{org:N}:{provider}:{revision}:{keyId}");

    public async Task<OrganizationProviderCredential> ReadAsync(ProjectScope scope, string provider, CancellationToken ct)
    {
        if (!Supported(provider)) return new(false, null);
        await using var c = await Db.OpenAsync(db, scope, ct);
        await using var cmd = Db.Command(c, null, scope, Guid.Empty, """
            SELECT revision,enabled,key_id,encrypted FROM execution.organization_model_providers
            WHERE org=@org AND provider=@provider
            """, ("provider", provider));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct) || !r.GetBoolean(1)) return new(false, null);
        var secret = r.IsDBNull(3) ? null :
            vault.DecryptBound(Aad(scope.OrganizationId, provider, r.GetInt64(0), r.GetString(2)),
                r.GetString(2), r.GetFieldValue<byte[]>(3));
        return new(provider == "mock" || secret is not null, secret);
    }
}
