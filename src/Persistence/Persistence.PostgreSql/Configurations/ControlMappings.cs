using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Configurations;

internal static class ControlMappings
{
    internal static void Configure(ModelBuilder model)
    {
        ConfigureAudit(model.Entity<AuditRow>());
        ConfigureBootstrapReceipts(model.Entity<BootstrapReceiptsRow>());
        ConfigureDrafts(model.Entity<DraftsRow>());
        ConfigureOrgMembers(model.Entity<OrgMembersRow>());
        ConfigureOrganizations(model.Entity<OrganizationsRow>());
        ConfigureProjectDirectory(model.Entity<ProjectDirectoryRow>());
        ConfigureProjectMembers(model.Entity<ProjectMembersRow>());
        ConfigureProjectRoles(model.Entity<ProjectRolesRow>());
        ConfigureRoleBindings(model.Entity<RoleBindingsRow>());
        ConfigureServiceAccounts(model.Entity<ServiceAccountsRow>());
    }

    internal static void ConfigureAudit(EntityTypeBuilder<AuditRow> table)
    {
        table.ToTable("audit", "control", definition =>
        {
            definition.HasCheckConstraint("audit_actor_check",
                "((length(actor) >= 1) AND (length(actor) <= 256))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("audit_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Actor)
            .HasColumnName("actor")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.Action)
            .HasColumnName("action")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.TargetId)
            .HasColumnName("target_id")
            .HasColumnType("uuid")
            .HasColumnOrder(6);
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(7);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(8)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasIndex(row => new { row.Org, row.Project, row.CreatedAt, row.Id })
            .HasDatabaseName("control_audit_list")
            .IsDescending(false, false, true, false);
    }

    private static void ConfigureBootstrapReceipts(EntityTypeBuilder<BootstrapReceiptsRow> table)
    {
        table.ToTable("bootstrap_receipts", "control");
        table.HasKey(row => new { row.Org, row.Project })
            .HasName("bootstrap_receipts_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();

        table.HasOne<ProjectDirectoryRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("bootstrap_receipts_org_project_fkey");
    }

    internal static void ConfigureDrafts(
        EntityTypeBuilder<DraftsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("drafts", "control", definition =>
        {
            definition.HasCheckConstraint("drafts_body_check",
                "(octet_length(body) <= 65536)");
            definition.HasCheckConstraint("drafts_kind_check",
                "(kind = ANY (ARRAY['workflow'::text, 'agent'::text, 'task'::text]))");
            definition.HasCheckConstraint("drafts_name_check",
                "((length(name) >= 1) AND (length(name) <= 128))");
            definition.HasCheckConstraint("drafts_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("drafts_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.Body)
            .HasColumnName("body")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(7)
            .HasDefaultValueSql("1");
        table.Property(row => row.Archived)
            .HasColumnName("archived")
            .HasColumnType("boolean")
            .HasColumnOrder(8)
            .HasDefaultValueSql("false");
        table.Property(row => row.PublishedDeployment)
            .HasColumnName("published_deployment")
            .HasColumnType("uuid")
            .HasColumnOrder(9);
        table.Property(row => row.PublishedRevision)
            .HasColumnName("published_revision")
            .HasColumnType("bigint")
            .HasColumnOrder(10);
        table.Property(row => row.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(11)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasIndex(row => new { row.Org, row.Project, row.Kind, row.UpdatedAt, row.Id })
            .HasDatabaseName("drafts_list")
            .IsDescending(false, false, false, true, false);

        if (includeRelationships)
        {
            table.HasOne<ProjectsRow>()
                .WithMany()
                .HasForeignKey(row => new { row.Org, row.Project })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("drafts_org_project_fkey");

            table.HasOne<DeploymentsRow>()
                .WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.PublishedDeployment })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("drafts_org_project_published_deployment_fkey");
        }
    }

    internal static void ConfigureOrgMembers(
        EntityTypeBuilder<OrgMembersRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("org_members", "control", definition =>
        {
            definition.HasCheckConstraint("org_members_role_check",
                "(role = ANY (ARRAY['admin'::text, 'member'::text]))");
            definition.HasCheckConstraint("org_members_subject_check",
                "((length(subject) >= 1) AND (length(subject) <= 256))");
        });
        table.HasKey(row => new { row.Org, row.Subject })
            .HasName("org_members_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Subject)
            .HasColumnName("subject")
            .HasColumnType("text")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Role)
            .HasColumnName("role")
            .HasColumnType("text")
            .HasColumnOrder(3);

        if (includeRelationships)
        {
            table.HasOne<OrganizationsRow>().WithMany()
                .HasForeignKey(row => row.Org)
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("org_members_org_fkey");

            table.HasIndex(row => new { row.Subject, row.Org })
                .HasDatabaseName("org_member_subject");
        }
    }

    internal static void ConfigureOrganizations(EntityTypeBuilder<OrganizationsRow> table)
    {
        table.ToTable("organizations", "control", definition =>
        {
            definition.HasCheckConstraint("organizations_name_check",
                "((length(name) >= 1) AND (length(name) <= 128))");
            definition.HasCheckConstraint("organizations_org_check",
                "(org <> '00000000-0000-0000-0000-000000000000'::uuid)");
        });
        table.HasKey(row => row.Org)
            .HasName("organizations_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text")
            .HasColumnOrder(2);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(3)
            .HasDefaultValueSql("clock_timestamp()");
    }

    internal static void ConfigureProjectDirectory(
        EntityTypeBuilder<ProjectDirectoryRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("project_directory", "control", definition =>
        {
            definition.HasCheckConstraint("project_directory_name_check",
                "((length(name) >= 1) AND (length(name) <= 128))");
        });
        table.HasKey(row => new { row.Org, row.Project })
            .HasName("project_directory_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text")
            .HasColumnOrder(3);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(4)
            .HasDefaultValueSql("clock_timestamp()");

        if (includeRelationships)
        {
            table.HasOne<OrganizationsRow>().WithMany()
                .HasForeignKey(row => row.Org)
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("project_directory_org_fkey");

            table.HasOne<ProjectsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("project_directory_org_project_fkey");
        }
    }

    internal static void ConfigureProjectMembers(
        EntityTypeBuilder<ProjectMembersRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("project_members", "control", definition =>
        {
            definition.HasCheckConstraint("project_members_role_check",
                "(role = ANY (ARRAY['admin'::text, 'reader'::text, 'editor'::text, 'publisher'::text, 'operator'::text]))");
            definition.HasCheckConstraint("project_members_subject_check",
                "((length(subject) >= 1) AND (length(subject) <= 256))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Subject })
            .HasName("project_members_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Subject)
            .HasColumnName("subject")
            .HasColumnType("text")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Role)
            .HasColumnName("role")
            .HasColumnType("text")
            .HasColumnOrder(4);

        if (includeRelationships)
        {
            table.HasOne<ProjectDirectoryRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("project_members_org_project_fkey");

            table.HasIndex(row => new { row.Subject, row.Org, row.Project })
                .HasDatabaseName("project_member_subject");
        }
    }

    internal static void ConfigureProjectRoles(
        EntityTypeBuilder<ProjectRolesRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("project_roles", "control", definition =>
        {
            definition.HasCheckConstraint("project_roles_name_check",
                "((length(name) >= 1) AND (length(name) <= 128))");
            definition.HasCheckConstraint("project_roles_permissions_check",
                "cardinality(permissions) BETWEEN 1 AND 4 AND permissions <@ ARRAY['read','edit','publish','operate']::text[]");
            definition.HasCheckConstraint("project_roles_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("project_roles_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.Permissions)
            .HasColumnName("permissions")
            .HasColumnType("text[]")
            .HasColumnOrder(5);
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(6)
            .HasDefaultValueSql("1");

        if (includeRelationships)
        {
            table.HasOne<ProjectDirectoryRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("project_roles_org_project_fkey");
        }
    }

    internal static void ConfigureRoleBindings(
        EntityTypeBuilder<RoleBindingsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("role_bindings", "control", definition =>
        {
            definition.HasCheckConstraint("role_bindings_subject_check",
                "((length(subject) >= 1) AND (length(subject) <= 256))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Subject })
            .HasName("role_bindings_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Subject)
            .HasColumnName("subject")
            .HasColumnType("text")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.RoleId)
            .HasColumnName("role_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);

        if (includeRelationships)
        {
            table.HasOne<ProjectRolesRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.RoleId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("role_bindings_org_project_role_id_fkey");

            table.HasIndex(row => new { row.Subject, row.Org, row.Project })
                .HasDatabaseName("custom_role_subject");
        }
    }

    internal static void ConfigureServiceAccounts(
        EntityTypeBuilder<ServiceAccountsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("service_accounts", "control", definition =>
        {
            definition.HasCheckConstraint("service_accounts_name_check",
                "((length(name) >= 1) AND (length(name) <= 128))");
            definition.HasCheckConstraint("service_accounts_revision_check",
                "(revision > 0)");
            definition.HasCheckConstraint("service_accounts_token_hash_check",
                "(octet_length(token_hash) = 32)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("service_accounts_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.RoleId)
            .HasColumnName("role_id")
            .HasColumnType("uuid")
            .HasColumnOrder(5);
        table.Property(row => row.TokenHash)
            .HasColumnName("token_hash")
            .HasColumnType("bytea")
            .HasColumnOrder(6);
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(7)
            .HasDefaultValueSql("1");
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(8)
            .HasDefaultValueSql("true");
        table.Property(row => row.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(9);

        if (includeRelationships)
        {
            table.HasOne<ProjectRolesRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.RoleId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("service_accounts_org_project_role_id_fkey");
        }
    }
}
