namespace WionAgent.ControlPlane.Api;

internal abstract class ScopedRow
{
    public Guid Org { get; set; }
    public Guid Project { get; set; }
}
internal sealed class DraftRow : ScopedRow
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string Body { get; set; } = "";
    public long Revision { get; set; }
    public bool Archived { get; set; }
    public Guid? PublishedDeployment { get; set; }
    public long? PublishedRevision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
internal sealed class VersionRow : ScopedRow
{
    public Guid VersionId { get; set; }
    public string Kind { get; set; } = "";
    public string Digest { get; set; } = "";
    public string CanonicalJson { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
}
internal sealed class DeploymentRow : ScopedRow
{
    public Guid DeploymentId { get; set; }
    public string Digest { get; set; } = "";
    public string CanonicalJson { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
}
internal sealed class DeploymentAccessRow : ScopedRow
{
    public Guid DeploymentId { get; set; }
    public bool Enabled { get; set; }
}
internal sealed class AuditRow : ScopedRow
{
    public Guid Id { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public Guid TargetId { get; set; }
    public long? Revision { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
internal sealed class RunRow : ScopedRow
{
    public Guid RunId { get; set; }
    public Guid DeploymentId { get; set; }
    public string Status { get; set; } = "";
    public decimal BudgetLimit { get; set; }
    public decimal ReservedUsd { get; set; }
    public decimal SpentUsd { get; set; }
    public long Revision { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
internal sealed class KnowledgeAccessRow : ScopedRow
{
    public Guid DeploymentId { get; set; }
    public Guid DocumentVersion { get; set; }
    public string Digest { get; set; } = "";
    public bool Enabled { get; set; }
}
internal sealed class ConversationRow : ScopedRow
{
    public Guid ConversationId { get; set; }
    public Guid DeploymentId { get; set; }
    public bool Consent { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public long Revision { get; set; }
}
internal sealed class UsageRow : ScopedRow
{
    public Guid RunId { get; set; }
    public Guid CallId { get; set; }
    public string EventType { get; set; } = "";
    public decimal ReservedDelta { get; set; }
    public decimal SpentDelta { get; set; }
    public Guid PriceVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
internal sealed class BudgetRow
{
    public Guid Org { get; set; }
    public Guid Account { get; set; }
    public string Kind { get; set; } = "";
    public decimal LimitUsd { get; set; }
    public decimal ReservedUsd { get; set; }
    public decimal SpentUsd { get; set; }
    public bool Blocked { get; set; }
}
