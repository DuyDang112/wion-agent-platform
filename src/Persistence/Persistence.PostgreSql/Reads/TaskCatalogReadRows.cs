namespace WionAgent.Persistence.PostgreSql.Reads;

public sealed class TaskCatalogVersionRow : ScopedRow
{
    public Guid CapabilityVersion
    {
        get; set;
    }

    public Guid TaskId
    {
        get; set;
    }

    public string Kind { get; set; } = null!;
}

public sealed class DefinitionKeyReadRow : ScopedRow
{
    public Guid VersionId
    {
        get; set;
    }

    public string Kind { get; set; } = null!;

    public string Name { get; set; } = null!;

    public int Version
    {
        get; set;
    }

    public string Digest { get; set; } = null!;
}

public sealed class TaskPermissionReadRow : ScopedRow
{
    public Guid CapabilityVersion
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

public sealed class McpToolVersionReadRow : ScopedRow
{
    public Guid Id
    {
        get; set;
    }

    public Guid CapabilityVersion
    {
        get; set;
    }

    public string CapabilityJson { get; set; } = null!;

    public string Digest { get; set; } = null!;
}

public sealed class ToolPermissionReadRow : ScopedRow
{
    public Guid ToolId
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
