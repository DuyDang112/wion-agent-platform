using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>AES-256-GCM using a configured key ring. Bind ciphertext to exact scope, immutable reference and artifact kind.</summary>
public sealed class ArtifactCrypto : IDisposable
{
    private readonly Dictionary<string, byte[]> _keys;
    public string ActiveKeyId { get; }
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public ArtifactCrypto(string activeKeyId, IReadOnlyDictionary<string, byte[]> keys)
    {
        if (string.IsNullOrWhiteSpace(activeKeyId) || !keys.ContainsKey(activeKeyId) || keys.Any(k => k.Value.Length != 32))
            throw new ArgumentException("AES-256 key ring required.");
        ActiveKeyId = activeKeyId;
        _keys = keys.ToDictionary(k => k.Key, k => k.Value.ToArray(), StringComparer.Ordinal);
    }
    public static ArtifactCrypto Load()
    {
        var id = Environment.GetEnvironmentVariable("WION_ARTIFACT_KEY_ID") ?? "local-v1";
        var key = Environment.GetEnvironmentVariable("WION_ARTIFACT_KEY_BASE64")
            ?? throw new InvalidOperationException("Set WION_ARTIFACT_KEY_BASE64 (32 random bytes).");
        var raw = Convert.FromBase64String(key);
        try { return new(id, new Dictionary<string, byte[]> { [id] = raw }); }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }
    public byte[] Encrypt(ProjectScope scope, Guid run, ArtifactReference reference, string kind, string json)
    {
        if (!JsonPayload.Matches(reference, json)) throw new InvalidDataException("Invalid artifact.");
        var bytes = Utf8.GetBytes(json);
        try
        {
            var result = new byte[bytes.Length + 28];
            RandomNumberGenerator.Fill(result.AsSpan(0, 12));
            using var aes = new AesGcm(_keys[ActiveKeyId], 16);
            aes.Encrypt(result.AsSpan(0, 12), bytes, result.AsSpan(28), result.AsSpan(12, 16),
                Aad(scope, run, reference, kind, ActiveKeyId));
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public string? Decrypt(ProjectScope scope, Guid run, ArtifactReference reference, string kind, string keyId, byte[] cipher)
    {
        if (!_keys.TryGetValue(keyId, out var key) || reference.SizeBytes is < 1 or > RuntimeBounds.MaxJsonBytes
            || cipher.Length != reference.SizeBytes + 28) return null;
        var bytes = new byte[cipher.Length - 28];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(cipher.AsSpan(0, 12), cipher.AsSpan(28), cipher.AsSpan(12, 16), bytes,
                Aad(scope, run, reference, kind, keyId));
            var json = Utf8.GetString(bytes);
            return JsonPayload.Matches(reference, json) ? json : null;
        }
        catch (CryptographicException) { return null; }
        catch (DecoderFallbackException) { return null; }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    private static byte[] Aad(ProjectScope scope, Guid run, ArtifactReference reference, string kind, string keyId) =>
        JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, scope, run, reference, kind, keyId });
    public void Dispose() { foreach (var key in _keys.Values) CryptographicOperations.ZeroMemory(key); }
}
