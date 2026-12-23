using System.Security.Cryptography;
using System.Text;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Separate key from artifact encryption. Keys are loaded from trusted process configuration.</summary>
public sealed class ProviderCredentialVault : IDisposable
{
    private readonly byte[]? key;
    public string KeyId { get; }
    public bool Available => key is not null;

    public ProviderCredentialVault(string? base64Key, string? keyId)
    {
        KeyId = keyId ?? "v1";
        if (KeyId.Length is < 1 or > 64 || KeyId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))) throw new InvalidOperationException("Invalid credential key ID.");
        if (string.IsNullOrEmpty(base64Key)) return;
        key = Convert.FromBase64String(base64Key);
        if (key.Length != 32) throw new InvalidOperationException("Credential key must be 256 bits.");
    }

    public static ProviderCredentialVault Load()
    {
        var credential = Environment.GetEnvironmentVariable("WION_CREDENTIAL_KEY_BASE64");
        var artifact = Environment.GetEnvironmentVariable("WION_ARTIFACT_KEY_BASE64");
        if (!string.IsNullOrEmpty(credential) && credential == artifact)
            throw new InvalidOperationException("Use a distinct provider-credential encryption key.");
        return new(credential, Environment.GetEnvironmentVariable("WION_CREDENTIAL_KEY_ID"));
    }

    public void Dispose()
    {
        if (key is not null) CryptographicOperations.ZeroMemory(key);
    }

    public byte[] Encrypt(ProjectScope scope, long revision, string secret) =>
        EncryptBound(Aad(scope, revision), secret);

    public byte[] EncryptBound(byte[] aad, string secret)
    {
        if (key is null) throw new InvalidOperationException("Credential key not configured.");
        var plaintext = Encoding.UTF8.GetBytes(secret);
        try
        {
            var output = new byte[28 + plaintext.Length];
            RandomNumberGenerator.Fill(output.AsSpan(0, 12));
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(output.AsSpan(0, 12), plaintext, output.AsSpan(28), output.AsSpan(12, 16), aad);
            return output;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public string? Decrypt(ProjectScope scope, long revision, string keyId, byte[] encrypted) =>
        DecryptBound(Aad(scope, revision), keyId, encrypted);

    public string? DecryptBound(byte[] aad, string keyId, byte[] encrypted)
    {
        if (key is null || keyId != KeyId || encrypted.Length is < 29 or > 4124) return null;
        var bytes = new byte[encrypted.Length - 28];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(encrypted.AsSpan(0, 12), encrypted.AsSpan(28), encrypted.AsSpan(12, 16), bytes, aad);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private byte[] Aad(ProjectScope scope, long revision) =>
        Encoding.UTF8.GetBytes($"wion:provider:openai:{scope.OrganizationId:N}:{scope.ProjectId:N}:{revision}:{KeyId}");
}
