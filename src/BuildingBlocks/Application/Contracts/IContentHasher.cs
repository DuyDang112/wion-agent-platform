using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Canonical fingerprinting port.</summary>
public interface IContentHasher
{
    /// <summary>Validate JSON and hash canonical content; same semantic request must map to same fingerprint.</summary>
    string HashCanonicalJson(string json);
}
