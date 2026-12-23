using WionAgent.Runtime.Abstractions;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed record SetModelVersionEnabled(
    long ExpectedRevision,
    bool Enabled);

public sealed record PlatformModelAudit(
    long Id,
    string Actor,
    string Action,
    Guid ModelVersionId,
    long Revision,
    DateTimeOffset CreatedAt);

public sealed record ModelEntitlement(
    Guid Id,
    PublishedModelSpec Model,
    ModelCostQuote Price,
    bool Enabled,
    long Revision,
    bool PlatformEnabled,
    bool OrganizationEnabled,
    bool EffectiveEnabled);
