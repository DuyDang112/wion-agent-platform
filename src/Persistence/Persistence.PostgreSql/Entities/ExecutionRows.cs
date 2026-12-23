namespace WionAgent.Persistence.PostgreSql.Entities;

internal sealed class ActivityLeasesRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public string ActivityId { get; set; } = null!;
    public Guid InvocationId
    {
        get; set;
    }
    public string StepKey { get; set; } = null!;
    public int Attempt
    {
        get; set;
    }
    public string WorkflowRunId { get; set; } = null!;
    public string Pool { get; set; } = null!;
    public string WorkerId { get; set; } = null!;
    public Guid Fence
    {
        get; set;
    }
    public DateTimeOffset ExpiresAt
    {
        get; set;
    }
}

internal sealed class AgentConversationsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid ConversationId
    {
        get; set;
    }
    public Guid DeploymentId
    {
        get; set;
    }
    public bool Consent
    {
        get; set;
    }
    public DateTimeOffset ExpiresAt
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public Guid? LatestRunId
    {
        get; set;
    }
    public string? LatestRef
    {
        get; set;
    }
}

internal sealed class ApprovalRequestsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public string NodeId { get; set; } = null!;
    public DateTimeOffset Deadline
    {
        get; set;
    }
    public string? Decision
    {
        get; set;
    }
    public Guid? CommandId
    {
        get; set;
    }
    public DateTimeOffset? DecidedAt
    {
        get; set;
    }
}

internal sealed class ArtifactsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public Guid ArtifactId
    {
        get; set;
    }
    public string Digest { get; set; } = null!;
    public int SizeBytes
    {
        get; set;
    }
    public string Kind { get; set; } = null!;
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
    public byte[] Cipher { get; set; } = null!;
    public string KeyId { get; set; } = null!;
    public DateTimeOffset? ExpiresAt
    {
        get; set;
    }
}

public sealed class KnowledgeAccessRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid DeploymentId
    {
        get; set;
    }
    public Guid DocumentVersion
    {
        get; set;
    }
    public string Digest { get; set; } = null!;
    public bool Enabled
    {
        get; set;
    }
}

internal sealed class OutboxRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public Guid CommandId
    {
        get; set;
    }
    public string Kind { get; set; } = null!;
    public int SequenceNo
    {
        get; set;
    }
    public string State { get; set; } = null!;
    public Guid? Lease
    {
        get; set;
    }
    public DateTimeOffset? LeaseUntil
    {
        get; set;
    }
    public int Attempts
    {
        get; set;
    }
    public DateTimeOffset NextAttempt
    {
        get; set;
    }
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
    public string? LastError
    {
        get; set;
    }
}

internal sealed class RunConversationsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public Guid ConversationId
    {
        get; set;
    }
    public long PinnedRevision
    {
        get; set;
    }
    public Guid? PriorRunId
    {
        get; set;
    }
    public string? PriorRef
    {
        get; set;
    }
    public string State { get; set; } = null!;
}

internal sealed class RunsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public Guid DeploymentId
    {
        get; set;
    }
    public string ManifestDigest { get; set; } = null!;
    public string AdmissionFingerprint { get; set; } = null!;
    public string Status { get; set; } = null!;
    public decimal BudgetLimit
    {
        get; set;
    }
    public decimal ReservedUsd
    {
        get; set;
    }
    public decimal SpentUsd
    {
        get; set;
    }
    public bool Blocked
    {
        get; set;
    }
    public string? ResultJson
    {
        get; set;
    }
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
    public DateTimeOffset? FinishedAt
    {
        get; set;
    }
    public string StartJson { get; set; } = null!;
    public string? TemporalRunId
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public Guid? CancelCommand
    {
        get; set;
    }
    public DateTimeOffset? ProjectionCheckedAt
    {
        get; set;
    }
    public string? DynamicNext
    {
        get; set;
    }
    public Guid? ProjectionLease
    {
        get; set;
    }
    public DateTimeOffset? ProjectionLeaseUntil
    {
        get; set;
    }
    public string? TraceParent
    {
        get; set;
    }
}

internal sealed class StepExecutionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public string NodeId { get; set; } = null!;
    public Guid InvocationId
    {
        get; set;
    }
    public int Attempt
    {
        get; set;
    }
    public Guid? CapabilityVersion
    {
        get; set;
    }
    public string InputRef { get; set; } = null!;
    public string? ResultJson
    {
        get; set;
    }
    public string State { get; set; } = null!;
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
    public DateTimeOffset? FinishedAt
    {
        get; set;
    }
}

internal sealed class ToolCallsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public string NodeId { get; set; } = null!;
    public Guid InvocationId
    {
        get; set;
    }
    public Guid CapabilityVersion
    {
        get; set;
    }
    public string InputDigest { get; set; } = null!;
    public string HandlerKey { get; set; } = null!;
    public bool Mutation
    {
        get; set;
    }
    public int DispatchAttempt
    {
        get; set;
    }
    public string State { get; set; } = null!;
    public string? OutputRef
    {
        get; set;
    }
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
    public DateTimeOffset? FinishedAt
    {
        get; set;
    }
    public string? RequestFingerprint
    {
        get; set;
    }
}

internal sealed class ToolReconciliationRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public string NodeId { get; set; } = null!;
    public string Outcome { get; set; } = null!;
    public string EvidenceDigest { get; set; } = null!;
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}
