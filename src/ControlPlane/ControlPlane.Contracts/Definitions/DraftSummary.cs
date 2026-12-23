namespace WionAgent.ControlPlane.Contracts.Definitions;

public sealed record DraftSummary(
    Guid Id,
    string Kind,
    string Name,
    long Revision,
    bool Archived,
    Guid? PublishedDeployment,
    long? PublishedRevision,
    DateTimeOffset UpdatedAt);
