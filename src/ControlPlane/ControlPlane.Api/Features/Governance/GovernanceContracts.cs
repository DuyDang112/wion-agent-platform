namespace WionAgent.ControlPlane.Api;

public sealed record SetProjectRole(string Name, string[] Permissions, long ExpectedRevision);
public sealed record ProjectRole(Guid Id, string Name, string[] Permissions, long Revision);
public sealed record RoleBinding(string Subject, Guid? RoleId);
public sealed record CreateServiceAccount(Guid Id, string Name, Guid RoleId, int LifetimeDays);
public sealed record RotateServiceAccount(long ExpectedRevision, int LifetimeDays);
public sealed record ServiceAccountInfo(Guid Id, string Name, Guid RoleId, long Revision, bool Enabled, DateTimeOffset ExpiresAt);
public sealed record IssuedServiceAccount(ServiceAccountInfo Account, string Token)
{
    public override string ToString() => $"ServiceAccount {Account.Id}; token=[redacted]";
}
public sealed record MonthlyBudgetLimit(DateOnly Month, decimal? LimitUsd, long ExpectedRevision);
public sealed record MonthlyBudgetSummary(DateOnly Month, decimal? LimitUsd, decimal ReservedUsd, decimal SpentUsd, long Revision);
public sealed record CredentialChange(long ExpectedRevision, string? ApiKey)
{
    public override string ToString() => $"CredentialChange revision={ExpectedRevision}; secret=[redacted]";
}
public sealed record CredentialInfo(long Revision, bool Enabled, string KeyId, DateTimeOffset UpdatedAt);
public sealed record RegisterModelVersion(string Provider, decimal InputUsdPerToken, decimal OutputUsdPerToken, decimal CachedInputUsdPerToken, string? ModelName = null);
public sealed record SetModelVersionEnabled(long ExpectedRevision, bool Enabled);
public sealed record RegisteredModelVersion(Guid Id, WionAgent.Runtime.Abstractions.PublishedModelSpec Model,
    WionAgent.Runtime.Abstractions.ModelCostQuote Price, bool Enabled, long Revision);

public sealed record MonthlyProjectCost(Guid ProjectId, string Name, decimal? LimitUsd, decimal ReservedUsd, decimal SpentUsd, long Revision);
