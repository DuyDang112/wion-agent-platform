namespace WionAgent.Persistence.PostgreSql.Entities;

public sealed class PlatformModelAuditRow
{
    public long Id
    {
        get; set;
    }
    public string Actor { get; set; } = null!;
    public string Action { get; set; } = null!;
    public Guid ModelVersion
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}

public sealed class DefinitionKeysRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public string Kind { get; set; } = null!;
    public string Name { get; set; } = null!;
    public int Version
    {
        get; set;
    }
    public Guid VersionId
    {
        get; set;
    }
    public string Digest { get; set; } = null!;
}

internal sealed class DeploymentAccessRow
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
    public bool Enabled
    {
        get; set;
    }
}

internal sealed class DeploymentsRow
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
    public string Digest { get; set; } = null!;
    public string CanonicalJson { get; set; } = null!;
    public DateTimeOffset PublishedAt
    {
        get; set;
    }
}

public sealed class OrganizationModelAccessRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid ModelVersion
    {
        get; set;
    }
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
}

public sealed class PlatformModelCatalogRow
{
    public Guid ModelVersion
    {
        get; set;
    }
    public Guid PriceVersion
    {
        get; set;
    }
    public string ModelJson { get; set; } = null!;
    public string PriceJson { get; set; } = null!;
    public string ModelDigest { get; set; } = null!;
    public string PriceDigest { get; set; } = null!;
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}

public sealed class ProjectModelAccessRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid ModelVersion
    {
        get; set;
    }
    public Guid PriceVersion
    {
        get; set;
    }
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
}

public sealed class ProjectSettingsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public bool AdmissionsEnabled
    {
        get; set;
    }
    public bool AllowMock
    {
        get; set;
    }
    public bool AllowOpenai
    {
        get; set;
    }
    public string DefaultProvider { get; set; } = null!;
    public bool AllowMutations
    {
        get; set;
    }
    public decimal MaxRunBudgetUsd
    {
        get; set;
    }
    public int MaxActiveRuns
    {
        get; set;
    }
    public bool AllowAnthropic
    {
        get; set;
    }
    public bool AllowLocal
    {
        get; set;
    }
}

public sealed class ProjectsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public bool Active
    {
        get; set;
    }
}

internal sealed class PublishedVersionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid VersionId
    {
        get; set;
    }
    public string Kind { get; set; } = null!;
    public string Digest { get; set; } = null!;
    public string CanonicalJson { get; set; } = null!;
    public DateTimeOffset PublishedAt
    {
        get; set;
    }
}

internal sealed class WorkerCredentialsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public string Pool { get; set; } = null!;
    public string TokenHash { get; set; } = null!;
    public bool Enabled
    {
        get; set;
    }
}

internal sealed class WorkerPoolTemplatesRow
{
    public string Pool { get; set; } = null!;
    public string TokenHash { get; set; } = null!;
}

internal sealed class WorkerPoolTopologyRow
{
    public string Pool { get; set; } = null!;
    public int ShardCount
    {
        get; set;
    }
}
