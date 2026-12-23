namespace WionAgent.Persistence.PostgreSql.Entities;

public sealed class AuditRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }

    public Guid Id
    {
        get; set;
    }

    public string Actor { get; set; } = null!;

    public string Action { get; set; } = null!;

    public Guid TargetId
    {
        get; set;
    }

    public long? Revision
    {
        get; set;
    }

    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}

internal sealed class BootstrapReceiptsRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }
}

public sealed class DraftsRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }

    public Guid Id
    {
        get; set;
    }

    public string Kind { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Body { get; set; } = null!;

    public long Revision
    {
        get; set;
    }

    public bool Archived
    {
        get; set;
    }

    public Guid? PublishedDeployment
    {
        get; set;
    }

    public long? PublishedRevision
    {
        get; set;
    }

    public DateTimeOffset UpdatedAt
    {
        get; set;
    }
}

public sealed class OrgMembersRow
{
    public Guid Org
    {
        get; set;
    }

    public string Subject { get; set; } = null!;

    public string Role { get; set; } = null!;
}

public sealed class OrganizationsRow
{
    public Guid Org
    {
        get; set;
    }

    public string Name { get; set; } = null!;

    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}

public sealed class ProjectDirectoryRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }

    public string Name { get; set; } = null!;

    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}

public sealed class ProjectMembersRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }

    public string Subject { get; set; } = null!;

    public string Role { get; set; } = null!;
}

public sealed class ProjectRolesRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }

    public Guid Id
    {
        get; set;
    }

    public string Name { get; set; } = null!;

    public string[] Permissions { get; set; } = null!;

    public long Revision
    {
        get; set;
    }
}

public sealed class RoleBindingsRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }

    public string Subject { get; set; } = null!;

    public Guid RoleId
    {
        get; set;
    }
}

public sealed class ServiceAccountsRow
{
    public Guid Org
    {
        get; set;
    }

    public Guid Project
    {
        get; set;
    }

    public Guid Id
    {
        get; set;
    }

    public string Name { get; set; } = null!;

    public Guid RoleId
    {
        get; set;
    }

    public byte[] TokenHash { get; set; } = null!;

    public long Revision
    {
        get; set;
    }

    public bool Enabled
    {
        get; set;
    }

    public DateTimeOffset ExpiresAt
    {
        get; set;
    }
}
