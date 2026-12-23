using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Configurations;

internal static class GovernanceMappings
{
    internal static void Configure(ModelBuilder model)
    {
        ConfigurePlatformModelAudit(model.Entity<PlatformModelAuditRow>());
        ConfigureDefinitionKeys(model.Entity<DefinitionKeysRow>());
        ConfigureDeploymentAccess(model.Entity<DeploymentAccessRow>());
        ConfigureDeployments(model.Entity<DeploymentsRow>());
        ConfigureOrganizationModelAccess(model.Entity<OrganizationModelAccessRow>());
        ConfigurePlatformModelCatalog(model.Entity<PlatformModelCatalogRow>());
        ConfigureProjectModelAccess(model.Entity<ProjectModelAccessRow>());
        ConfigureProjectSettings(model.Entity<ProjectSettingsRow>());
        ConfigureProjects(model.Entity<ProjectsRow>());
        ConfigurePublishedVersions(model.Entity<PublishedVersionsRow>());
        ConfigureWorkerCredentials(model.Entity<WorkerCredentialsRow>());
        ConfigureWorkerPoolTemplates(model.Entity<WorkerPoolTemplatesRow>());
        ConfigureWorkerPoolTopology(model.Entity<WorkerPoolTopologyRow>());
    }

    internal static void ConfigurePlatformModelAudit(EntityTypeBuilder<PlatformModelAuditRow> table)
    {
        table.ToTable("platform_model_audit", "control", definition =>
        {
            definition.HasCheckConstraint("platform_model_audit_action_check",
                "(action = ANY (ARRAY['registered'::text, 'enabled'::text, 'disabled'::text]))");
            definition.HasCheckConstraint("platform_model_audit_actor_check",
                "((length(actor) >= 1) AND (length(actor) <= 256))");
            definition.HasCheckConstraint("platform_model_audit_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => row.Id)
            .HasName("platform_model_audit_pkey");

        table.Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("bigint")
            .HasColumnOrder(1)
            .UseIdentityAlwaysColumn();
        table.Property(row => row.Actor)
            .HasColumnName("actor")
            .HasColumnType("text")
            .HasColumnOrder(2);
        table.Property(row => row.Action)
            .HasColumnName("action")
            .HasColumnType("text")
            .HasColumnOrder(3);
        table.Property(row => row.ModelVersion)
            .HasColumnName("model_version")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(5);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(6)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasOne<PlatformModelCatalogRow>().WithMany()
            .HasForeignKey(row => row.ModelVersion)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("platform_model_audit_model_version_fkey");
    }

    internal static void ConfigureDefinitionKeys(
        EntityTypeBuilder<DefinitionKeysRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("definition_keys", "execution", definition =>
        {
            definition.HasCheckConstraint("definition_keys_version_check",
                "(version > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Kind, row.Name, row.Version })
            .HasName("definition_keys_pkey");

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
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.Version)
            .HasColumnName("version")
            .HasColumnType("integer")
            .HasColumnOrder(5)
            .ValueGeneratedNever();
        table.Property(row => row.VersionId)
            .HasColumnName("version_id")
            .HasColumnType("uuid")
            .HasColumnOrder(6);
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(7);

        if (includeRelationships)
        {
            table.HasOne<PublishedVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.VersionId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("definition_keys_org_project_version_id_fkey");
        }
    }

    private static void ConfigureDeploymentAccess(EntityTypeBuilder<DeploymentAccessRow> table)
    {
        table.ToTable("deployment_access", "execution");
        table.HasKey(row => new { row.Org, row.Project, row.DeploymentId })
            .HasName("deployment_access_pkey");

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
        table.Property(row => row.DeploymentId)
            .HasColumnName("deployment_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(4)
            .HasDefaultValueSql("true");

        table.HasOne<DeploymentsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.DeploymentId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("deployment_access_org_project_deployment_id_fkey");
    }

    private static void ConfigureDeployments(EntityTypeBuilder<DeploymentsRow> table)
    {
        table.ToTable("deployments", "execution", definition =>
        {
            definition.HasCheckConstraint("deployments_canonical_json_check",
                "(octet_length(canonical_json) <= 65536)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.DeploymentId })
            .HasName("deployments_pkey");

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
        table.Property(row => row.DeploymentId)
            .HasColumnName("deployment_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.CanonicalJson)
            .HasColumnName("canonical_json")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.PublishedAt)
            .HasColumnName("published_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(6)
            .HasDefaultValueSql("clock_timestamp()");
    }

    internal static void ConfigureOrganizationModelAccess(
        EntityTypeBuilder<OrganizationModelAccessRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("organization_model_access", "execution", definition =>
        {
            definition.HasCheckConstraint("organization_model_access_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.ModelVersion })
            .HasName("organization_model_access_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.ModelVersion)
            .HasColumnName("model_version")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(3)
            .HasDefaultValueSql("true");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(4)
            .HasDefaultValueSql("1");

        if (includeRelationships)
        {
            table.HasOne<PlatformModelCatalogRow>().WithMany()
                .HasForeignKey(row => row.ModelVersion)
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("organization_model_access_model_version_fkey");

            table.HasOne<OrganizationsRow>().WithMany()
                .HasForeignKey(row => row.Org)
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("organization_model_access_org_fkey");
        }
    }

    internal static void ConfigurePlatformModelCatalog(EntityTypeBuilder<PlatformModelCatalogRow> table)
    {
        table.ToTable("platform_model_catalog", "execution", definition =>
        {
            definition.HasCheckConstraint("platform_model_catalog_check",
                "(model_digest = encode(sha256(convert_to(model_json, 'UTF8'::name)), 'hex'::text))");
            definition.HasCheckConstraint("platform_model_catalog_check1",
                "(price_digest = encode(sha256(convert_to(price_json, 'UTF8'::name)), 'hex'::text))");
            definition.HasCheckConstraint("platform_model_catalog_check2",
                "((((model_json)::jsonb ->> 'PriceVersionId'::text))::uuid = price_version)");
            definition.HasCheckConstraint("platform_model_catalog_check3",
                "((((price_json)::jsonb ->> 'PriceVersionId'::text))::uuid = price_version)");
            definition.HasCheckConstraint("platform_model_catalog_model_json_check",
                "((octet_length(model_json) >= 1) AND (octet_length(model_json) <= 8192))");
            definition.HasCheckConstraint("platform_model_catalog_price_json_check",
                "((octet_length(price_json) >= 1) AND (octet_length(price_json) <= 8192))");
            definition.HasCheckConstraint("platform_model_catalog_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => row.ModelVersion)
            .HasName("platform_model_catalog_pkey");

        table.Property(row => row.ModelVersion)
            .HasColumnName("model_version")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.PriceVersion)
            .HasColumnName("price_version")
            .HasColumnType("uuid")
            .HasColumnOrder(2);
        table.Property(row => row.ModelJson)
            .HasColumnName("model_json")
            .HasColumnType("text")
            .HasColumnOrder(3);
        table.Property(row => row.PriceJson)
            .HasColumnName("price_json")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.ModelDigest)
            .HasColumnName("model_digest")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.PriceDigest)
            .HasColumnName("price_digest")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(7)
            .HasDefaultValueSql("true");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(8)
            .HasDefaultValueSql("1");
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(9)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasAlternateKey(row => new { row.ModelVersion, row.PriceVersion })
            .HasName("platform_model_catalog_model_version_price_version_key");
    }

    internal static void ConfigureProjectModelAccess(
        EntityTypeBuilder<ProjectModelAccessRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("project_model_access", "execution", definition =>
        {
            definition.HasCheckConstraint("model_registry_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.ModelVersion })
            .HasName("model_registry_pkey");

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
        table.Property(row => row.ModelVersion)
            .HasColumnName("model_version")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.PriceVersion)
            .HasColumnName("price_version")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(5)
            .HasDefaultValueSql("true");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(6)
            .HasDefaultValueSql("1");

        if (includeRelationships)
        {
            table.HasOne<PublishedVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ModelVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("model_registry_org_project_model_version_fkey");

            table.HasOne<PublishedVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.PriceVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("model_registry_org_project_price_version_fkey");

            table.HasOne<PlatformModelCatalogRow>().WithMany()
                .HasForeignKey(row => new { row.ModelVersion, row.PriceVersion })
                .HasPrincipalKey(row => new { row.ModelVersion, row.PriceVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("project_catalog_version_fk");

            table.HasOne<OrganizationModelAccessRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.ModelVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("project_org_entitlement_fk");
        }
    }

    internal static void ConfigureProjectSettings(
        EntityTypeBuilder<ProjectSettingsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("project_settings", "execution", definition =>
        {
            definition.HasCheckConstraint("project_settings_check",
                "(((default_provider = 'mock'::text) AND allow_mock) OR ((default_provider = 'openai'::text) AND allow_openai))");
            definition.HasCheckConstraint("project_settings_default_provider_check",
                "(default_provider = ANY (ARRAY['mock'::text, 'openai'::text]))");
            definition.HasCheckConstraint("project_settings_max_active_runs_check",
                "((max_active_runs >= 1) AND (max_active_runs <= 10000))");
            definition.HasCheckConstraint("project_settings_max_run_budget_usd_check",
                "((max_run_budget_usd >= (0)::numeric) AND (max_run_budget_usd <= (100)::numeric))");
            definition.HasCheckConstraint("project_settings_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project })
            .HasName("project_settings_pkey");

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
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(3)
            .HasDefaultValueSql("1");
        table.Property(row => row.AdmissionsEnabled)
            .HasColumnName("admissions_enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(4)
            .HasDefaultValueSql("true");
        table.Property(row => row.AllowMock)
            .HasColumnName("allow_mock")
            .HasColumnType("boolean")
            .HasColumnOrder(5)
            .HasDefaultValueSql("true");
        table.Property(row => row.AllowOpenai)
            .HasColumnName("allow_openai")
            .HasColumnType("boolean")
            .HasColumnOrder(6)
            .HasDefaultValueSql("true");
        table.Property(row => row.DefaultProvider)
            .HasColumnName("default_provider")
            .HasColumnType("text")
            .HasColumnOrder(7)
            .HasDefaultValueSql("'mock'::text");
        table.Property(row => row.AllowMutations)
            .HasColumnName("allow_mutations")
            .HasColumnType("boolean")
            .HasColumnOrder(8)
            .HasDefaultValueSql("true");
        table.Property(row => row.MaxRunBudgetUsd)
            .HasColumnName("max_run_budget_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(9)
            .HasPrecision(20, 8)
            .HasDefaultValueSql("100");
        table.Property(row => row.MaxActiveRuns)
            .HasColumnName("max_active_runs")
            .HasColumnType("integer")
            .HasColumnOrder(10)
            .HasDefaultValueSql("10000");
        table.Property(row => row.AllowAnthropic)
            .HasColumnName("allow_anthropic")
            .HasColumnType("boolean")
            .HasColumnOrder(11)
            .HasDefaultValueSql("false");
        table.Property(row => row.AllowLocal)
            .HasColumnName("allow_local")
            .HasColumnType("boolean")
            .HasColumnOrder(12)
            .HasDefaultValueSql("false");

        if (includeRelationships)
        {
            table.HasOne<ProjectsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("project_settings_org_project_fkey");
        }
    }

    internal static void ConfigureProjects(EntityTypeBuilder<ProjectsRow> table)
    {
        table.ToTable("projects", "execution");
        table.HasKey(row => new { row.Org, row.Project })
            .HasName("projects_pkey");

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
        table.Property(row => row.Active)
            .HasColumnName("active")
            .HasColumnType("boolean")
            .HasColumnOrder(3)
            .HasDefaultValueSql("true");
    }

    private static void ConfigurePublishedVersions(EntityTypeBuilder<PublishedVersionsRow> table)
    {
        table.ToTable("published_versions", "execution", definition =>
        {
            definition.HasCheckConstraint("published_versions_canonical_json_check",
                "(octet_length(canonical_json) <= 65536)");
            definition.HasCheckConstraint("published_versions_kind_check",
                "(kind = ANY (ARRAY['agent'::text, 'model'::text, 'policy'::text, 'tool'::text, 'price'::text, 'capability'::text, 'workflow'::text, 'knowledge'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.VersionId })
            .HasName("published_versions_pkey");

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
        table.Property(row => row.VersionId)
            .HasColumnName("version_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.CanonicalJson)
            .HasColumnName("canonical_json")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.PublishedAt)
            .HasColumnName("published_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(7)
            .HasDefaultValueSql("clock_timestamp()");
    }

    private static void ConfigureWorkerCredentials(EntityTypeBuilder<WorkerCredentialsRow> table)
    {
        table.ToTable("worker_credentials", "execution", definition =>
        {
            definition.HasCheckConstraint("worker_credentials_pool_check",
                "(pool = ANY (ARRAY['agent'::text, 'task'::text, 'operator'::text, 'dispatch'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Pool })
            .HasName("worker_credentials_pkey");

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
        table.Property(row => row.Pool)
            .HasColumnName("pool")
            .HasColumnType("text")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.TokenHash)
            .HasColumnName("token_hash")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(5)
            .HasDefaultValueSql("true");
    }

    private static void ConfigureWorkerPoolTemplates(EntityTypeBuilder<WorkerPoolTemplatesRow> table)
    {
        table.ToTable("worker_pool_templates", "execution", definition =>
        {
            definition.HasCheckConstraint("worker_pool_templates_pool_check",
                "(pool = ANY (ARRAY['agent'::text, 'task'::text, 'operator'::text, 'dispatch'::text]))");
            definition.HasCheckConstraint("worker_pool_templates_token_hash_check",
                "(length(token_hash) = 64)");
        });
        table.HasKey(row => row.Pool)
            .HasName("worker_pool_templates_pkey");

        table.Property(row => row.Pool)
            .HasColumnName("pool")
            .HasColumnType("text")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.TokenHash)
            .HasColumnName("token_hash")
            .HasColumnType("text")
            .HasColumnOrder(2);
    }

    private static void ConfigureWorkerPoolTopology(EntityTypeBuilder<WorkerPoolTopologyRow> table)
    {
        table.ToTable("worker_pool_topology", "execution", definition =>
        {
            definition.HasCheckConstraint("worker_pool_topology_pool_check",
                "(pool = ANY (ARRAY['agent'::text, 'task'::text, 'operator'::text, 'dispatch'::text]))");
            definition.HasCheckConstraint("worker_pool_topology_shard_count_check",
                "((shard_count >= 1) AND (shard_count <= 16))");
        });
        table.HasKey(row => row.Pool)
            .HasName("worker_pool_topology_pkey");

        table.Property(row => row.Pool)
            .HasColumnName("pool")
            .HasColumnType("text")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.ShardCount)
            .HasColumnName("shard_count")
            .HasColumnType("integer")
            .HasColumnOrder(2)
            .HasDefaultValueSql("1");
    }
}
