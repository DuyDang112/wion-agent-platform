using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Strict UTF-8, bounded JSON and immutable bytes; no canonicalization of admitted data.</summary>
public static class JsonPayload
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public static bool IsValid(string json)
    {
        if (json is null) return false;
        try
        {
            if (Utf8.GetByteCount(json) is < 1 or > RuntimeBounds.MaxJsonBytes) return false;
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            { MaxDepth = RuntimeBounds.MaxJsonDepth, AllowDuplicateProperties = false });
            return true;
        }
        catch (JsonException) { return false; }
        catch (EncoderFallbackException) { return false; }
    }
    public static ArtifactReference Reference(Guid id, string json)
    {
        var bytes = Utf8.GetBytes(json);
        return new(id, Convert.ToHexStringLower(SHA256.HashData(bytes)), "application/json", bytes.Length);
    }
    public static bool Matches(ArtifactReference reference, string json) =>
        IsValid(json) && reference == Reference(reference.ArtifactId, json);
}
