using WionAgent.Runtime.Abstractions;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed record RegisterModelVersion(
    string Provider,
    decimal InputUsdPerToken,
    decimal OutputUsdPerToken,
    decimal CachedInputUsdPerToken,
    string? ModelName = null);

public sealed record RegisteredModelVersion(
    Guid Id,
    PublishedModelSpec Model,
    ModelCostQuote Price,
    bool Enabled,
    long Revision);

public sealed record ProjectModel(
    string Provider,
    string Model,
    Guid ModelVersionId,
    Guid PriceVersionId,
    bool Enabled,
    bool Default);
