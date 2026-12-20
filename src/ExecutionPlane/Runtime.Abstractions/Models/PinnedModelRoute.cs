namespace WionAgent.Runtime.Abstractions;

public sealed record PinnedModelRoute(Guid AgentVersionId, Guid ModelVersionId,
    string ManifestDigest, string Provider, string Model, int MaxOutputTokens)
{
    public Guid PriceVersionId { get; init; }
    public Guid PolicyVersionId { get; init; }
}
