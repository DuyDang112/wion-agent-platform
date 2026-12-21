using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace WionAgent.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class InitialPlatformBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $baseline$
                BEGIN
                    IF to_regnamespace('control') IS NOT NULL OR to_regnamespace('execution') IS NOT NULL THEN
                        RAISE EXCEPTION 'The initial platform migration requires empty platform schemas';
                    END IF;
                END;
                $baseline$;
                """);

            migrationBuilder.EnsureSchema(
                name: "execution");

            migrationBuilder.EnsureSchema(
                name: "control");

            migrationBuilder.CreateTable(
                name: "audit",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor = table.Column<string>(type: "text", nullable: false),
                    action = table.Column<string>(type: "text", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("audit_pkey", x => new { x.org, x.project, x.id });
                    table.CheckConstraint("audit_actor_check", "((length(actor) >= 1) AND (length(actor) <= 256))");
                });

            migrationBuilder.CreateTable(
                name: "budget_accounts",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    account = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    limit_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    reserved_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValueSql: "0"),
                    spent_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValueSql: "0"),
                    blocked = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false")
                },
                constraints: table =>
                {
                    table.PrimaryKey("budget_accounts_pkey", x => new { x.org, x.kind, x.account });
                    table.CheckConstraint("budget_accounts_kind_check", "(kind = ANY (ARRAY['org'::text, 'project'::text]))");
                    table.CheckConstraint("budget_accounts_limit_usd_check", "(limit_usd >= (0)::numeric)");
                    table.CheckConstraint("budget_accounts_reserved_usd_check", "(reserved_usd >= (0)::numeric)");
                    table.CheckConstraint("budget_accounts_spent_usd_check", "(spent_usd >= (0)::numeric)");
                });

            migrationBuilder.CreateTable(
                name: "deployments",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    deployment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false),
                    canonical_json = table.Column<string>(type: "text", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("deployments_pkey", x => new { x.org, x.project, x.deployment_id });
                    table.CheckConstraint("deployments_canonical_json_check", "(octet_length(canonical_json) <= 65536)");
                });

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("organizations_pkey", x => x.org);
                    table.CheckConstraint("organizations_name_check", "((length(name) >= 1) AND (length(name) <= 128))");
                    table.CheckConstraint("organizations_org_check", "(org <> '00000000-0000-0000-0000-000000000000'::uuid)");
                });

            migrationBuilder.CreateTable(
                name: "platform_model_catalog",
                schema: "execution",
                columns: table => new
                {
                    model_version = table.Column<Guid>(type: "uuid", nullable: false),
                    price_version = table.Column<Guid>(type: "uuid", nullable: false),
                    model_json = table.Column<string>(type: "text", nullable: false),
                    price_json = table.Column<string>(type: "text", nullable: false),
                    model_digest = table.Column<string>(type: "text", nullable: false),
                    price_digest = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("platform_model_catalog_pkey", x => x.model_version);
                    table.UniqueConstraint("platform_model_catalog_model_version_price_version_key", x => new { x.model_version, x.price_version });
                    table.CheckConstraint("platform_model_catalog_check", "(model_digest = encode(sha256(convert_to(model_json, 'UTF8'::name)), 'hex'::text))");
                    table.CheckConstraint("platform_model_catalog_check1", "(price_digest = encode(sha256(convert_to(price_json, 'UTF8'::name)), 'hex'::text))");
                    table.CheckConstraint("platform_model_catalog_check2", "((((model_json)::jsonb ->> 'PriceVersionId'::text))::uuid = price_version)");
                    table.CheckConstraint("platform_model_catalog_check3", "((((price_json)::jsonb ->> 'PriceVersionId'::text))::uuid = price_version)");
                    table.CheckConstraint("platform_model_catalog_model_json_check", "((octet_length(model_json) >= 1) AND (octet_length(model_json) <= 8192))");
                    table.CheckConstraint("platform_model_catalog_price_json_check", "((octet_length(price_json) >= 1) AND (octet_length(price_json) <= 8192))");
                    table.CheckConstraint("platform_model_catalog_revision_check", "(revision > 0)");
                });

            migrationBuilder.CreateTable(
                name: "projects",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true")
                },
                constraints: table =>
                {
                    table.PrimaryKey("projects_pkey", x => new { x.org, x.project });
                });

            migrationBuilder.CreateTable(
                name: "published_versions",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false),
                    canonical_json = table.Column<string>(type: "text", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("published_versions_pkey", x => new { x.org, x.project, x.version_id });
                    table.CheckConstraint("published_versions_canonical_json_check", "(octet_length(canonical_json) <= 65536)");
                    table.CheckConstraint("published_versions_kind_check", "(kind = ANY (ARRAY['agent'::text, 'model'::text, 'policy'::text, 'tool'::text, 'price'::text, 'capability'::text, 'workflow'::text, 'knowledge'::text]))");
                });

            migrationBuilder.CreateTable(
                name: "runs",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deployment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    manifest_digest = table.Column<string>(type: "text", nullable: false),
                    admission_fingerprint = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    budget_limit = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    reserved_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValueSql: "0"),
                    spent_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValueSql: "0"),
                    blocked = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    result_json = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    start_json = table.Column<string>(type: "text", nullable: false),
                    temporal_run_id = table.Column<string>(type: "text", nullable: true),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    cancel_command = table.Column<Guid>(type: "uuid", nullable: true),
                    projection_checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dynamic_next = table.Column<string>(type: "text", nullable: true),
                    projection_lease = table.Column<Guid>(type: "uuid", nullable: true),
                    projection_lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    trace_parent = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("runs_pkey", x => new { x.org, x.project, x.run_id });
                    table.CheckConstraint("runs_budget_limit_check", "(budget_limit >= (0)::numeric)");
                    table.CheckConstraint("runs_reserved_usd_check", "(reserved_usd >= (0)::numeric)");
                    table.CheckConstraint("runs_spent_usd_check", "(spent_usd >= (0)::numeric)");
                    table.CheckConstraint("runs_status_check", "(status = ANY (ARRAY['accepted'::text, 'running'::text, 'cancel_requested'::text, 'completed'::text, 'failed'::text, 'needs_reconciliation'::text, 'canceled'::text]))");
                    table.CheckConstraint("runs_trace_parent_check", "(length(trace_parent) <= 128)");
                });

            migrationBuilder.CreateTable(
                name: "worker_credentials",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    pool = table.Column<string>(type: "text", nullable: false),
                    token_hash = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true")
                },
                constraints: table =>
                {
                    table.PrimaryKey("worker_credentials_pkey", x => new { x.org, x.project, x.pool });
                    table.CheckConstraint("worker_credentials_pool_check", "(pool = ANY (ARRAY['agent'::text, 'task'::text, 'operator'::text, 'dispatch'::text]))");
                });

            migrationBuilder.CreateTable(
                name: "worker_pool_templates",
                schema: "execution",
                columns: table => new
                {
                    pool = table.Column<string>(type: "text", nullable: false),
                    token_hash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("worker_pool_templates_pkey", x => x.pool);
                    table.CheckConstraint("worker_pool_templates_pool_check", "(pool = ANY (ARRAY['agent'::text, 'task'::text, 'operator'::text, 'dispatch'::text]))");
                    table.CheckConstraint("worker_pool_templates_token_hash_check", "(length(token_hash) = 64)");
                });

            migrationBuilder.CreateTable(
                name: "worker_pool_topology",
                schema: "execution",
                columns: table => new
                {
                    pool = table.Column<string>(type: "text", nullable: false),
                    shard_count = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("worker_pool_topology_pkey", x => x.pool);
                    table.CheckConstraint("worker_pool_topology_pool_check", "(pool = ANY (ARRAY['agent'::text, 'task'::text, 'operator'::text, 'dispatch'::text]))");
                    table.CheckConstraint("worker_pool_topology_shard_count_check", "((shard_count >= 1) AND (shard_count <= 16))");
                });

            migrationBuilder.CreateTable(
                name: "monthly_budgets",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    account = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    limit_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    reserved_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValueSql: "0"),
                    spent_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValueSql: "0"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("monthly_budgets_pkey", x => new { x.org, x.kind, x.account, x.month });
                    table.CheckConstraint("monthly_budgets_kind_check", "(kind = ANY (ARRAY['org'::text, 'project'::text]))");
                    table.CheckConstraint("monthly_budgets_limit_usd_check", "(limit_usd >= (0)::numeric)");
                    table.CheckConstraint("monthly_budgets_month_check", "(EXTRACT(day FROM month) = (1)::numeric)");
                    table.CheckConstraint("monthly_budgets_reserved_usd_check", "(reserved_usd >= (0)::numeric)");
                    table.CheckConstraint("monthly_budgets_revision_check", "(revision > 0)");
                    table.CheckConstraint("monthly_budgets_spent_usd_check", "(spent_usd >= (0)::numeric)");
                    table.ForeignKey(
                        name: "monthly_budgets_org_kind_account_fkey",
                        columns: x => new { x.org, x.kind, x.account },
                        principalSchema: "execution",
                        principalTable: "budget_accounts",
                        principalColumns: new[] { "org", "kind", "account" });
                });

            migrationBuilder.CreateTable(
                name: "deployment_access",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    deployment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true")
                },
                constraints: table =>
                {
                    table.PrimaryKey("deployment_access_pkey", x => new { x.org, x.project, x.deployment_id });
                    table.ForeignKey(
                        name: "deployment_access_org_project_deployment_id_fkey",
                        columns: x => new { x.org, x.project, x.deployment_id },
                        principalSchema: "execution",
                        principalTable: "deployments",
                        principalColumns: new[] { "org", "project", "deployment_id" });
                });

            migrationBuilder.CreateTable(
                name: "org_members",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("org_members_pkey", x => new { x.org, x.subject });
                    table.CheckConstraint("org_members_role_check", "(role = ANY (ARRAY['admin'::text, 'member'::text]))");
                    table.CheckConstraint("org_members_subject_check", "((length(subject) >= 1) AND (length(subject) <= 256))");
                    table.ForeignKey(
                        name: "org_members_org_fkey",
                        column: x => x.org,
                        principalSchema: "control",
                        principalTable: "organizations",
                        principalColumn: "org");
                });

            migrationBuilder.CreateTable(
                name: "organization_model_providers",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1"),
                    key_id = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'v1'::text"),
                    encrypted = table.Column<byte[]>(type: "bytea", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("organization_model_providers_pkey", x => new { x.org, x.provider });
                    table.CheckConstraint("organization_model_providers_check", "((provider <> 'mock'::text) OR (encrypted IS NULL))");
                    table.CheckConstraint("organization_model_providers_encrypted_check", "((encrypted IS NULL) OR ((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124)))");
                    table.CheckConstraint("organization_model_providers_provider_check", "(provider = ANY (ARRAY['mock'::text, 'openai'::text, 'anthropic'::text, 'local'::text]))");
                    table.CheckConstraint("organization_model_providers_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "organization_model_providers_org_fkey",
                        column: x => x.org,
                        principalSchema: "control",
                        principalTable: "organizations",
                        principalColumn: "org");
                });

            migrationBuilder.CreateTable(
                name: "organization_model_access",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    model_version = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("organization_model_access_pkey", x => new { x.org, x.model_version });
                    table.CheckConstraint("organization_model_access_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "organization_model_access_model_version_fkey",
                        column: x => x.model_version,
                        principalSchema: "execution",
                        principalTable: "platform_model_catalog",
                        principalColumn: "model_version");
                    table.ForeignKey(
                        name: "organization_model_access_org_fkey",
                        column: x => x.org,
                        principalSchema: "control",
                        principalTable: "organizations",
                        principalColumn: "org");
                });

            migrationBuilder.CreateTable(
                name: "platform_model_audit",
                schema: "control",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    actor = table.Column<string>(type: "text", nullable: false),
                    action = table.Column<string>(type: "text", nullable: false),
                    model_version = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("platform_model_audit_pkey", x => x.id);
                    table.CheckConstraint("platform_model_audit_action_check", "(action = ANY (ARRAY['registered'::text, 'enabled'::text, 'disabled'::text]))");
                    table.CheckConstraint("platform_model_audit_actor_check", "((length(actor) >= 1) AND (length(actor) <= 256))");
                    table.CheckConstraint("platform_model_audit_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "platform_model_audit_model_version_fkey",
                        column: x => x.model_version,
                        principalSchema: "execution",
                        principalTable: "platform_model_catalog",
                        principalColumn: "model_version");
                });

            migrationBuilder.CreateTable(
                name: "drafts",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1"),
                    archived = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    published_deployment = table.Column<Guid>(type: "uuid", nullable: true),
                    published_revision = table.Column<long>(type: "bigint", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("drafts_pkey", x => new { x.org, x.project, x.id });
                    table.CheckConstraint("drafts_body_check", "(octet_length(body) <= 65536)");
                    table.CheckConstraint("drafts_kind_check", "(kind = ANY (ARRAY['workflow'::text, 'agent'::text, 'task'::text]))");
                    table.CheckConstraint("drafts_name_check", "((length(name) >= 1) AND (length(name) <= 128))");
                    table.CheckConstraint("drafts_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "drafts_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "execution",
                        principalTable: "projects",
                        principalColumns: new[] { "org", "project" });
                    table.ForeignKey(
                        name: "drafts_org_project_published_deployment_fkey",
                        columns: x => new { x.org, x.project, x.published_deployment },
                        principalSchema: "execution",
                        principalTable: "deployments",
                        principalColumns: new[] { "org", "project", "deployment_id" });
                });

            migrationBuilder.CreateTable(
                name: "mcp_servers",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    endpoint = table.Column<string>(type: "text", nullable: false),
                    server_kind = table.Column<string>(type: "text", nullable: false),
                    token_endpoint = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    audience = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    scopes = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    authorization_endpoint = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    redirect_uri = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text")
                },
                constraints: table =>
                {
                    table.PrimaryKey("mcp_servers_pkey", x => new { x.org, x.project, x.id });
                    table.CheckConstraint("mcp_servers_endpoint_check", "((length(endpoint) >= 1) AND (length(endpoint) <= 2048))");
                    table.CheckConstraint("mcp_servers_name_check", "((length(name) >= 1) AND (length(name) <= 128))");
                    table.CheckConstraint("mcp_servers_server_kind_check", "(server_kind = ANY (ARRAY['internal'::text, 'external'::text]))");
                    table.ForeignKey(
                        name: "mcp_servers_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "execution",
                        principalTable: "projects",
                        principalColumns: new[] { "org", "project" });
                });

            migrationBuilder.CreateTable(
                name: "project_directory",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("project_directory_pkey", x => new { x.org, x.project });
                    table.CheckConstraint("project_directory_name_check", "((length(name) >= 1) AND (length(name) <= 128))");
                    table.ForeignKey(
                        name: "project_directory_org_fkey",
                        column: x => x.org,
                        principalSchema: "control",
                        principalTable: "organizations",
                        principalColumn: "org");
                    table.ForeignKey(
                        name: "project_directory_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "execution",
                        principalTable: "projects",
                        principalColumns: new[] { "org", "project" });
                });

            migrationBuilder.CreateTable(
                name: "project_settings",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1"),
                    admissions_enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    allow_mock = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    allow_openai = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    default_provider = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'mock'::text"),
                    allow_mutations = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    max_run_budget_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValueSql: "100"),
                    max_active_runs = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "10000"),
                    allow_anthropic = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    allow_local = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false")
                },
                constraints: table =>
                {
                    table.PrimaryKey("project_settings_pkey", x => new { x.org, x.project });
                    table.CheckConstraint("project_settings_check", "(((default_provider = 'mock'::text) AND allow_mock) OR ((default_provider = 'openai'::text) AND allow_openai))");
                    table.CheckConstraint("project_settings_default_provider_check", "(default_provider = ANY (ARRAY['mock'::text, 'openai'::text]))");
                    table.CheckConstraint("project_settings_max_active_runs_check", "((max_active_runs >= 1) AND (max_active_runs <= 10000))");
                    table.CheckConstraint("project_settings_max_run_budget_usd_check", "((max_run_budget_usd >= (0)::numeric) AND (max_run_budget_usd <= (100)::numeric))");
                    table.CheckConstraint("project_settings_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "project_settings_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "execution",
                        principalTable: "projects",
                        principalColumns: new[] { "org", "project" });
                });

            migrationBuilder.CreateTable(
                name: "provider_credentials",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    key_id = table.Column<string>(type: "text", nullable: false),
                    encrypted = table.Column<byte[]>(type: "bytea", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("provider_credentials_pkey", x => new { x.org, x.project, x.provider });
                    table.CheckConstraint("provider_credentials_check", "((enabled AND (encrypted IS NOT NULL) AND ((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124))) OR ((NOT enabled) AND (encrypted IS NULL)))");
                    table.CheckConstraint("provider_credentials_provider_check", "(provider = 'openai'::text)");
                    table.CheckConstraint("provider_credentials_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "provider_credentials_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "execution",
                        principalTable: "projects",
                        principalColumns: new[] { "org", "project" });
                });

            migrationBuilder.CreateTable(
                name: "definition_keys",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("definition_keys_pkey", x => new { x.org, x.project, x.kind, x.name, x.version });
                    table.CheckConstraint("definition_keys_version_check", "(version > 0)");
                    table.ForeignKey(
                        name: "definition_keys_org_project_version_id_fkey",
                        columns: x => new { x.org, x.project, x.version_id },
                        principalSchema: "execution",
                        principalTable: "published_versions",
                        principalColumns: new[] { "org", "project", "version_id" });
                });

            migrationBuilder.CreateTable(
                name: "knowledge_access",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    deployment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_version = table.Column<Guid>(type: "uuid", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true")
                },
                constraints: table =>
                {
                    table.PrimaryKey("knowledge_access_pkey", x => new { x.org, x.project, x.deployment_id, x.document_version });
                    table.ForeignKey(
                        name: "knowledge_access_org_project_deployment_id_fkey",
                        columns: x => new { x.org, x.project, x.deployment_id },
                        principalSchema: "execution",
                        principalTable: "deployments",
                        principalColumns: new[] { "org", "project", "deployment_id" });
                    table.ForeignKey(
                        name: "knowledge_access_org_project_document_version_fkey",
                        columns: x => new { x.org, x.project, x.document_version },
                        principalSchema: "execution",
                        principalTable: "published_versions",
                        principalColumns: new[] { "org", "project", "version_id" });
                });

            migrationBuilder.CreateTable(
                name: "activity_leases",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activity_id = table.Column<string>(type: "text", nullable: false),
                    invocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_key = table.Column<string>(type: "text", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    workflow_run_id = table.Column<string>(type: "text", nullable: false),
                    pool = table.Column<string>(type: "text", nullable: false),
                    worker_id = table.Column<string>(type: "text", nullable: false),
                    fence = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("activity_leases_pkey", x => new { x.org, x.project, x.run_id, x.activity_id });
                    table.CheckConstraint("activity_leases_attempt_check", "(attempt > 0)");
                    table.ForeignKey(
                        name: "activity_leases_org_project_run_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.CreateTable(
                name: "agent_conversations",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deployment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consent = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    latest_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    latest_ref = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("agent_conversations_pkey", x => new { x.org, x.project, x.conversation_id });
                    table.CheckConstraint("agent_conversations_check", "((latest_run_id IS NULL) = (latest_ref IS NULL))");
                    table.ForeignKey(
                        name: "agent_conversations_org_project_deployment_id_fkey",
                        columns: x => new { x.org, x.project, x.deployment_id },
                        principalSchema: "execution",
                        principalTable: "deployments",
                        principalColumns: new[] { "org", "project", "deployment_id" });
                    table.ForeignKey(
                        name: "agent_conversations_org_project_latest_run_id_fkey",
                        columns: x => new { x.org, x.project, x.latest_run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.CreateTable(
                name: "artifacts",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    artifact_id = table.Column<Guid>(type: "uuid", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false),
                    size_bytes = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    cipher = table.Column<byte[]>(type: "bytea", nullable: false),
                    key_id = table.Column<string>(type: "text", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("artifacts_pkey", x => new { x.org, x.project, x.run_id, x.artifact_id });
                    table.CheckConstraint("artifacts_kind_check", "(kind = ANY (ARRAY['input'::text, 'tool_output'::text, 'model_input'::text, 'candidate'::text, 'mapped_output'::text, 'agent_context'::text]))");
                    table.CheckConstraint("artifacts_size_bytes_check", "((size_bytes >= 1) AND (size_bytes <= 16384))");
                    table.CheckConstraint("cipher_bound", "(octet_length(cipher) = (size_bytes + 28))");
                    table.ForeignKey(
                        name: "artifacts_org_project_run_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.CreateTable(
                name: "model_calls",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    call_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fingerprint = table.Column<string>(type: "text", nullable: false),
                    fence = table.Column<Guid>(type: "uuid", nullable: false),
                    price_version = table.Column<Guid>(type: "uuid", nullable: false),
                    quote_json = table.Column<string>(type: "text", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    accounting = table.Column<string>(type: "text", nullable: false),
                    reserved_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    actual_usd = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    result_json = table.Column<string>(type: "text", nullable: true),
                    failure_json = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    finalized_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reconciliation_evidence = table.Column<string>(type: "text", nullable: true),
                    dispatch_attempt = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("model_calls_pkey", x => new { x.org, x.project, x.run_id, x.call_id });
                    table.CheckConstraint("model_calls_accounting_check", "(accounting = ANY (ARRAY['reserved'::text, 'pending'::text, 'settled'::text, 'released'::text]))");
                    table.CheckConstraint("model_calls_actual_usd_check", "(actual_usd >= (0)::numeric)");
                    table.CheckConstraint("model_calls_dispatch_attempt_check", "(dispatch_attempt > 0)");
                    table.CheckConstraint("model_calls_reserved_usd_check", "(reserved_usd >= (0)::numeric)");
                    table.CheckConstraint("model_calls_state_check", "(state = ANY (ARRAY['Dispatching'::text, 'UnknownOutcome'::text, 'Succeeded'::text, 'Failed'::text]))");
                    table.ForeignKey(
                        name: "model_calls_org_project_run_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.CreateTable(
                name: "outbox",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    command_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    sequence_no = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'pending'::text"),
                    lease = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    next_attempt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("outbox_pkey", x => new { x.org, x.project, x.run_id, x.command_id });
                    table.UniqueConstraint("outbox_org_project_run_id_sequence_no_key", x => new { x.org, x.project, x.run_id, x.sequence_no });
                    table.CheckConstraint("outbox_kind_check", "(kind = ANY (ARRAY['start'::text, 'cancel'::text, 'approval_signal'::text, 'approval_update'::text]))");
                    table.CheckConstraint("outbox_state_check", "(state = ANY (ARRAY['pending'::text, 'sent'::text, 'dead'::text]))");
                    table.ForeignKey(
                        name: "outbox_org_project_run_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.CreateTable(
                name: "step_executions",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false),
                    invocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    capability_version = table.Column<Guid>(type: "uuid", nullable: true),
                    input_ref = table.Column<string>(type: "text", nullable: false),
                    result_json = table.Column<string>(type: "text", nullable: true),
                    state = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("step_executions_pkey", x => new { x.org, x.project, x.run_id, x.node_id });
                    table.UniqueConstraint("step_executions_org_project_run_id_invocation_id_key", x => new { x.org, x.project, x.run_id, x.invocation_id });
                    table.CheckConstraint("step_executions_attempt_check", "(attempt > 0)");
                    table.CheckConstraint("step_executions_state_check", "(state = ANY (ARRAY['running'::text, 'completed'::text, 'failed'::text, 'needs_reconciliation'::text, 'canceled'::text]))");
                    table.ForeignKey(
                        name: "step_executions_org_project_run_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.CreateTable(
                name: "project_model_access",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    model_version = table.Column<Guid>(type: "uuid", nullable: false),
                    price_version = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("model_registry_pkey", x => new { x.org, x.project, x.model_version });
                    table.CheckConstraint("model_registry_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "model_registry_org_project_model_version_fkey",
                        columns: x => new { x.org, x.project, x.model_version },
                        principalSchema: "execution",
                        principalTable: "published_versions",
                        principalColumns: new[] { "org", "project", "version_id" });
                    table.ForeignKey(
                        name: "model_registry_org_project_price_version_fkey",
                        columns: x => new { x.org, x.project, x.price_version },
                        principalSchema: "execution",
                        principalTable: "published_versions",
                        principalColumns: new[] { "org", "project", "version_id" });
                    table.ForeignKey(
                        name: "project_catalog_version_fk",
                        columns: x => new { x.model_version, x.price_version },
                        principalSchema: "execution",
                        principalTable: "platform_model_catalog",
                        principalColumns: new[] { "model_version", "price_version" });
                    table.ForeignKey(
                        name: "project_org_entitlement_fk",
                        columns: x => new { x.org, x.model_version },
                        principalSchema: "execution",
                        principalTable: "organization_model_access",
                        principalColumns: new[] { "org", "model_version" });
                });

            migrationBuilder.CreateTable(
                name: "mcp_connections",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    server_id = table.Column<Guid>(type: "uuid", nullable: false),
                    auth_mode = table.Column<string>(type: "text", nullable: false),
                    client_id = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    key_id = table.Column<string>(type: "text", nullable: false),
                    encrypted = table.Column<byte[]>(type: "bytea", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1"),
                    oauth_refresh = table.Column<byte[]>(type: "bytea", nullable: true),
                    refresh_generation = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    refresh_claimed = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false")
                },
                constraints: table =>
                {
                    table.PrimaryKey("mcp_connections_pkey", x => new { x.org, x.project, x.id });
                    table.CheckConstraint("mcp_connections_auth_mode_check", "(auth_mode = ANY (ARRAY['bearer'::text, 'client_credentials'::text, 'token_exchange'::text]))");
                    table.CheckConstraint("mcp_connections_check", "((NOT enabled) OR (encrypted IS NOT NULL))");
                    table.CheckConstraint("mcp_connections_check1", "((oauth_refresh IS NULL) OR (enabled AND (auth_mode = 'bearer'::text) AND (expires_at IS NOT NULL)))");
                    table.CheckConstraint("mcp_connections_encrypted_check", "((encrypted IS NULL) OR ((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124)))");
                    table.CheckConstraint("mcp_connections_oauth_refresh_check", "((oauth_refresh IS NULL) OR ((octet_length(oauth_refresh) >= 29) AND (octet_length(oauth_refresh) <= 4124)))");
                    table.CheckConstraint("mcp_connections_refresh_generation_check", "(refresh_generation >= 0)");
                    table.CheckConstraint("mcp_connections_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "mcp_connections_org_project_server_id_fkey",
                        columns: x => new { x.org, x.project, x.server_id },
                        principalSchema: "execution",
                        principalTable: "mcp_servers",
                        principalColumns: new[] { "org", "project", "id" });
                });

            migrationBuilder.CreateTable(
                name: "bootstrap_receipts",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("bootstrap_receipts_pkey", x => new { x.org, x.project });
                    table.ForeignKey(
                        name: "bootstrap_receipts_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "control",
                        principalTable: "project_directory",
                        principalColumns: new[] { "org", "project" });
                });

            migrationBuilder.CreateTable(
                name: "project_members",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("project_members_pkey", x => new { x.org, x.project, x.subject });
                    table.CheckConstraint("project_members_role_check", "(role = ANY (ARRAY['admin'::text, 'reader'::text, 'editor'::text, 'publisher'::text, 'operator'::text]))");
                    table.CheckConstraint("project_members_subject_check", "((length(subject) >= 1) AND (length(subject) <= 256))");
                    table.ForeignKey(
                        name: "project_members_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "control",
                        principalTable: "project_directory",
                        principalColumns: new[] { "org", "project" });
                });

            migrationBuilder.CreateTable(
                name: "project_roles",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    permissions = table.Column<string[]>(type: "text[]", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("project_roles_pkey", x => new { x.org, x.project, x.id });
                    table.CheckConstraint("project_roles_name_check", "((length(name) >= 1) AND (length(name) <= 128))");
                    table.CheckConstraint("project_roles_permissions_check", "cardinality(permissions) BETWEEN 1 AND 4 AND permissions <@ ARRAY['read','edit','publish','operate']::text[]");
                    table.CheckConstraint("project_roles_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "project_roles_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "control",
                        principalTable: "project_directory",
                        principalColumns: new[] { "org", "project" });
                });

            migrationBuilder.CreateTable(
                name: "run_conversations",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pinned_revision = table.Column<long>(type: "bigint", nullable: false),
                    prior_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    prior_ref = table.Column<string>(type: "text", nullable: true),
                    state = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'pinned'::text")
                },
                constraints: table =>
                {
                    table.PrimaryKey("run_conversations_pkey", x => new { x.org, x.project, x.run_id });
                    table.CheckConstraint("run_conversations_check", "((prior_run_id IS NULL) = (prior_ref IS NULL))");
                    table.CheckConstraint("run_conversations_state_check", "(state = ANY (ARRAY['pinned'::text, 'saved'::text, 'skipped'::text]))");
                    table.ForeignKey(
                        name: "run_conversations_org_project_conversation_id_fkey",
                        columns: x => new { x.org, x.project, x.conversation_id },
                        principalSchema: "execution",
                        principalTable: "agent_conversations",
                        principalColumns: new[] { "org", "project", "conversation_id" });
                    table.ForeignKey(
                        name: "run_conversations_org_project_prior_run_id_fkey",
                        columns: x => new { x.org, x.project, x.prior_run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                    table.ForeignKey(
                        name: "run_conversations_org_project_run_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id },
                        principalSchema: "execution",
                        principalTable: "runs",
                        principalColumns: new[] { "org", "project", "run_id" });
                });

            migrationBuilder.CreateTable(
                name: "usage_ledger",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    call_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "text", nullable: false),
                    reserved_delta = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    spent_delta = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    price_version = table.Column<Guid>(type: "uuid", nullable: false),
                    evidence = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("usage_ledger_pkey", x => new { x.org, x.project, x.run_id, x.call_id, x.event_type });
                    table.CheckConstraint("usage_ledger_event_type_check", "(event_type = ANY (ARRAY['reserve'::text, 'settle'::text, 'release'::text, 'pending'::text, 'reconcile'::text]))");
                    table.ForeignKey(
                        name: "usage_ledger_org_project_run_id_call_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id, x.call_id },
                        principalSchema: "execution",
                        principalTable: "model_calls",
                        principalColumns: new[] { "org", "project", "run_id", "call_id" });
                });

            migrationBuilder.CreateTable(
                name: "approval_requests",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false),
                    deadline = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decision = table.Column<string>(type: "text", nullable: true),
                    command_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("approval_requests_pkey", x => new { x.org, x.project, x.run_id, x.node_id });
                    table.CheckConstraint("approval_requests_check", "(((decision IS NULL) AND (command_id IS NULL) AND (decided_at IS NULL)) OR ((decision = 'timeout'::text) AND (command_id IS NULL) AND (decided_at IS NOT NULL)) OR ((decision = ANY (ARRAY['approve'::text, 'reject'::text])) AND (command_id IS NOT NULL) AND (decided_at IS NOT NULL)))");
                    table.CheckConstraint("approval_requests_decision_check", "(decision = ANY (ARRAY['approve'::text, 'reject'::text, 'timeout'::text]))");
                    table.ForeignKey(
                        name: "approval_requests_org_project_run_id_node_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id, x.node_id },
                        principalSchema: "execution",
                        principalTable: "step_executions",
                        principalColumns: new[] { "org", "project", "run_id", "node_id" });
                });

            migrationBuilder.CreateTable(
                name: "tool_calls",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false),
                    invocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    capability_version = table.Column<Guid>(type: "uuid", nullable: false),
                    input_digest = table.Column<string>(type: "text", nullable: false),
                    handler_key = table.Column<string>(type: "text", nullable: false),
                    mutation = table.Column<bool>(type: "boolean", nullable: false),
                    dispatch_attempt = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    output_ref = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    request_fingerprint = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("tool_calls_pkey", x => new { x.org, x.project, x.run_id, x.node_id });
                    table.CheckConstraint("tool_calls_check", "((state = 'confirmed'::text) = (output_ref IS NOT NULL))");
                    table.CheckConstraint("tool_calls_request_fingerprint_check", "((request_fingerprint IS NULL) OR (request_fingerprint ~ '^[0-9a-f]{64}$'::text))");
                    table.CheckConstraint("tool_calls_state_check", "(state = ANY (ARRAY['dispatching'::text, 'confirmed'::text, 'unknown'::text]))");
                    table.ForeignKey(
                        name: "tool_calls_org_project_run_id_node_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id, x.node_id },
                        principalSchema: "execution",
                        principalTable: "step_executions",
                        principalColumns: new[] { "org", "project", "run_id", "node_id" });
                });

            migrationBuilder.CreateTable(
                name: "mcp_oauth_states",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    state_hash = table.Column<string>(type: "text", nullable: false),
                    actor = table.Column<string>(type: "text", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expected_revision = table.Column<long>(type: "bigint", nullable: false),
                    key_id = table.Column<string>(type: "text", nullable: false),
                    encrypted = table.Column<byte[]>(type: "bytea", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("mcp_oauth_states_pkey", x => new { x.org, x.project, x.state_hash });
                    table.CheckConstraint("mcp_oauth_states_encrypted_check", "((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124))");
                    table.ForeignKey(
                        name: "mcp_oauth_states_org_project_connection_id_fkey",
                        columns: x => new { x.org, x.project, x.connection_id },
                        principalSchema: "execution",
                        principalTable: "mcp_connections",
                        principalColumns: new[] { "org", "project", "id" });
                });

            migrationBuilder.CreateTable(
                name: "mcp_tools",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    capability_version = table.Column<Guid>(type: "uuid", nullable: false),
                    remote_name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    capability_json = table.Column<string>(type: "text", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("mcp_tools_pkey", x => new { x.org, x.project, x.id });
                    table.UniqueConstraint("mcp_tools_org_project_capability_version_key", x => new { x.org, x.project, x.capability_version });
                    table.CheckConstraint("mcp_tools_capability_json_check", "((octet_length(capability_json) >= 1) AND (octet_length(capability_json) <= 32768))");
                    table.CheckConstraint("mcp_tools_check", "(digest = encode(sha256(convert_to(capability_json, 'UTF8'::name)), 'hex'::text))");
                    table.CheckConstraint("mcp_tools_description_check", "(length(description) <= 2048)");
                    table.CheckConstraint("mcp_tools_remote_name_check", "((length(remote_name) >= 1) AND (length(remote_name) <= 128))");
                    table.ForeignKey(
                        name: "mcp_tools_org_project_connection_id_fkey",
                        columns: x => new { x.org, x.project, x.connection_id },
                        principalSchema: "execution",
                        principalTable: "mcp_connections",
                        principalColumns: new[] { "org", "project", "id" });
                });

            migrationBuilder.CreateTable(
                name: "role_bindings",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("role_bindings_pkey", x => new { x.org, x.project, x.subject });
                    table.CheckConstraint("role_bindings_subject_check", "((length(subject) >= 1) AND (length(subject) <= 256))");
                    table.ForeignKey(
                        name: "role_bindings_org_project_role_id_fkey",
                        columns: x => new { x.org, x.project, x.role_id },
                        principalSchema: "control",
                        principalTable: "project_roles",
                        principalColumns: new[] { "org", "project", "id" });
                });

            migrationBuilder.CreateTable(
                name: "service_accounts",
                schema: "control",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1"),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("service_accounts_pkey", x => new { x.org, x.project, x.id });
                    table.CheckConstraint("service_accounts_name_check", "((length(name) >= 1) AND (length(name) <= 128))");
                    table.CheckConstraint("service_accounts_revision_check", "(revision > 0)");
                    table.CheckConstraint("service_accounts_token_hash_check", "(octet_length(token_hash) = 32)");
                    table.ForeignKey(
                        name: "service_accounts_org_project_role_id_fkey",
                        columns: x => new { x.org, x.project, x.role_id },
                        principalSchema: "control",
                        principalTable: "project_roles",
                        principalColumns: new[] { "org", "project", "id" });
                });

            migrationBuilder.CreateTable(
                name: "tool_reconciliation",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false),
                    outcome = table.Column<string>(type: "text", nullable: false),
                    evidence_digest = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("tool_reconciliation_pkey", x => new { x.org, x.project, x.run_id, x.node_id });
                    table.CheckConstraint("tool_reconciliation_outcome_check", "(outcome = ANY (ARRAY['confirmed_effect'::text, 'no_effect'::text]))");
                    table.ForeignKey(
                        name: "tool_reconciliation_org_project_run_id_node_id_fkey",
                        columns: x => new { x.org, x.project, x.run_id, x.node_id },
                        principalSchema: "execution",
                        principalTable: "tool_calls",
                        principalColumns: new[] { "org", "project", "run_id", "node_id" });
                });

            migrationBuilder.CreateTable(
                name: "tool_permissions",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    tool_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("tool_permissions_pkey", x => new { x.org, x.project, x.tool_id });
                    table.CheckConstraint("tool_permissions_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "tool_permissions_org_project_tool_id_fkey",
                        columns: x => new { x.org, x.project, x.tool_id },
                        principalSchema: "execution",
                        principalTable: "mcp_tools",
                        principalColumns: new[] { "org", "project", "id" });
                });

            migrationBuilder.CreateTable(
                name: "http_connection_versions",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false),
                    canonical_json = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("http_connection_versions_pkey", x => new { x.org, x.project, x.version_id });
                    table.UniqueConstraint("http_connection_versions_org_project_connection_id_version__key", x => new { x.org, x.project, x.connection_id, x.version_id });
                    table.UniqueConstraint("http_connection_versions_org_project_connection_id_version_key", x => new { x.org, x.project, x.connection_id, x.version });
                    table.CheckConstraint("http_connection_versions_canonical_json_check", "((octet_length(canonical_json) >= 1) AND (octet_length(canonical_json) <= 16384))");
                    table.CheckConstraint("http_connection_versions_digest_check", "(digest ~ '^[0-9a-f]{64}$'::text)");
                    table.CheckConstraint("http_connection_versions_version_check", "(version > 0)");
                });

            migrationBuilder.CreateTable(
                name: "http_connections",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1"),
                    credential_version = table.Column<Guid>(type: "uuid", nullable: true),
                    credential_revision = table.Column<long>(type: "bigint", nullable: true),
                    credential_key = table.Column<string>(type: "text", nullable: true),
                    credential_cipher = table.Column<byte[]>(type: "bytea", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("http_connections_pkey", x => new { x.org, x.project, x.id });
                    table.UniqueConstraint("http_connections_org_project_name_key", x => new { x.org, x.project, x.name });
                    table.CheckConstraint("http_connections_check", "(((credential_version IS NULL) AND (credential_revision IS NULL) AND (credential_key IS NULL) AND (credential_cipher IS NULL)) OR ((credential_version IS NOT NULL) AND ((credential_revision >= 1) AND (credential_revision <= revision)) AND (credential_revision IS NOT NULL) AND (credential_key IS NOT NULL) AND (credential_cipher IS NOT NULL) AND ((octet_length(credential_cipher) >= 29) AND (octet_length(credential_cipher) <= 4124))))");
                    table.CheckConstraint("http_connections_name_check", "((length(name) >= 1) AND (length(name) <= 64))");
                    table.CheckConstraint("http_connections_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "http_connections_org_project_fkey",
                        columns: x => new { x.org, x.project },
                        principalSchema: "execution",
                        principalTable: "projects",
                        principalColumns: new[] { "org", "project" });
                    table.ForeignKey(
                        name: "http_connections_org_project_id_credential_version_fkey",
                        columns: x => new { x.org, x.project, x.id, x.credential_version },
                        principalSchema: "execution",
                        principalTable: "http_connection_versions",
                        principalColumns: new[] { "org", "project", "connection_id", "version_id" });
                });

            migrationBuilder.CreateTable(
                name: "http_operation_versions",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_version = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    digest = table.Column<string>(type: "text", nullable: false),
                    canonical_json = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("http_operation_versions_pkey", x => new { x.org, x.project, x.version_id });
                    table.UniqueConstraint("http_operation_versions_org_project_connection_version_name_key", x => new { x.org, x.project, x.connection_version, x.name, x.version });
                    table.UniqueConstraint("http_operation_versions_org_project_connection_version_vers_key", x => new { x.org, x.project, x.connection_version, x.version_id });
                    table.CheckConstraint("http_operation_versions_canonical_json_check", "((octet_length(canonical_json) >= 1) AND (octet_length(canonical_json) <= 65536))");
                    table.CheckConstraint("http_operation_versions_digest_check", "(digest ~ '^[0-9a-f]{64}$'::text)");
                    table.CheckConstraint("http_operation_versions_name_check", "((length(name) >= 1) AND (length(name) <= 64))");
                    table.CheckConstraint("http_operation_versions_version_check", "(version > 0)");
                    table.ForeignKey(
                        name: "http_operation_versions_org_project_connection_version_fkey",
                        columns: x => new { x.org, x.project, x.connection_version },
                        principalSchema: "execution",
                        principalTable: "http_connection_versions",
                        principalColumns: new[] { "org", "project", "version_id" });
                });

            migrationBuilder.CreateTable(
                name: "task_versions",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    capability_version = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    draft_revision = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    connection_version = table.Column<Guid>(type: "uuid", nullable: true),
                    operation_version = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("task_versions_pkey", x => new { x.org, x.project, x.capability_version });
                    table.CheckConstraint("task_versions_check", "(((kind = 'http'::text) AND (connection_version IS NOT NULL) AND (operation_version IS NOT NULL)) OR ((kind <> 'http'::text) AND (connection_version IS NULL) AND (operation_version IS NULL)))");
                    table.CheckConstraint("task_versions_draft_revision_check", "(draft_revision > 0)");
                    table.CheckConstraint("task_versions_kind_check", "(kind = ANY (ARRAY['http'::text, 'rule'::text, 'decision'::text, 'transform'::text, 'validation'::text]))");
                    table.ForeignKey(
                        name: "task_versions_org_project_capability_version_fkey",
                        columns: x => new { x.org, x.project, x.capability_version },
                        principalSchema: "execution",
                        principalTable: "published_versions",
                        principalColumns: new[] { "org", "project", "version_id" });
                    table.ForeignKey(
                        name: "task_versions_org_project_connection_version_operation_ver_fkey",
                        columns: x => new { x.org, x.project, x.connection_version, x.operation_version },
                        principalSchema: "execution",
                        principalTable: "http_operation_versions",
                        principalColumns: new[] { "org", "project", "connection_version", "version_id" });
                    table.ForeignKey(
                        name: "task_versions_org_project_task_id_fkey",
                        columns: x => new { x.org, x.project, x.task_id },
                        principalSchema: "control",
                        principalTable: "drafts",
                        principalColumns: new[] { "org", "project", "id" });
                });

            migrationBuilder.CreateTable(
                name: "task_permissions",
                schema: "execution",
                columns: table => new
                {
                    org = table.Column<Guid>(type: "uuid", nullable: false),
                    project = table.Column<Guid>(type: "uuid", nullable: false),
                    capability_version = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "1")
                },
                constraints: table =>
                {
                    table.PrimaryKey("task_permissions_pkey", x => new { x.org, x.project, x.capability_version });
                    table.CheckConstraint("task_permissions_revision_check", "(revision > 0)");
                    table.ForeignKey(
                        name: "task_permissions_org_project_capability_version_fkey",
                        columns: x => new { x.org, x.project, x.capability_version },
                        principalSchema: "execution",
                        principalTable: "task_versions",
                        principalColumns: new[] { "org", "project", "capability_version" });
                });

            migrationBuilder.CreateIndex(
                name: "approval_requests_org_project_run_id_command_id_key",
                schema: "execution",
                table: "approval_requests",
                columns: new[] { "org", "project", "run_id", "command_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "control_audit_list",
                schema: "control",
                table: "audit",
                columns: new[] { "org", "project", "created_at", "id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "drafts_list",
                schema: "control",
                table: "drafts",
                columns: new[] { "org", "project", "kind", "updated_at", "id" },
                descending: new[] { false, false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "mcp_oauth_expiry",
                schema: "execution",
                table: "mcp_oauth_states",
                columns: new[] { "org", "project", "expires_at" });

            migrationBuilder.CreateIndex(
                name: "model_calls_pending",
                schema: "execution",
                table: "model_calls",
                column: "created_at",
                filter: "(accounting = ANY (ARRAY['reserved'::text, 'pending'::text]))");

            migrationBuilder.CreateIndex(
                name: "model_pending_scope",
                schema: "execution",
                table: "model_calls",
                columns: new[] { "org", "project", "created_at" },
                filter: "(accounting = ANY (ARRAY['reserved'::text, 'pending'::text]))");

            migrationBuilder.CreateIndex(
                name: "org_member_subject",
                schema: "control",
                table: "org_members",
                columns: new[] { "subject", "org" });

            migrationBuilder.CreateIndex(
                name: "outbox_pending",
                schema: "execution",
                table: "outbox",
                columns: new[] { "org", "project", "next_attempt" },
                filter: "(state = 'pending'::text)");

            migrationBuilder.CreateIndex(
                name: "outbox_unresolved_scope",
                schema: "execution",
                table: "outbox",
                columns: new[] { "org", "project", "created_at" },
                filter: "(state = ANY (ARRAY['pending'::text, 'dead'::text]))");

            migrationBuilder.CreateIndex(
                name: "project_member_subject",
                schema: "control",
                table: "project_members",
                columns: new[] { "subject", "org", "project" });

            migrationBuilder.CreateIndex(
                name: "custom_role_subject",
                schema: "control",
                table: "role_bindings",
                columns: new[] { "subject", "org", "project" });

            migrationBuilder.CreateIndex(
                name: "active_runs_per_project",
                schema: "execution",
                table: "runs",
                columns: new[] { "org", "project" },
                filter: "(status = ANY (ARRAY['accepted'::text, 'running'::text, 'cancel_requested'::text]))");

            migrationBuilder.CreateIndex(
                name: "runs_projection",
                schema: "execution",
                table: "runs",
                columns: new[] { "org", "project", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "task_versions_by_task",
                schema: "execution",
                table: "task_versions",
                columns: new[] { "org", "project", "task_id", "capability_version" });

            migrationBuilder.AddForeignKey(
                name: "http_connection_versions_org_project_connection_id_fkey",
                schema: "execution",
                table: "http_connection_versions",
                columns: new[] { "org", "project", "connection_id" },
                principalSchema: "execution",
                principalTable: "http_connections",
                principalColumns: new[] { "org", "project", "id" });

            migrationBuilder.Sql("""
                ALTER TABLE execution.approval_requests
                    ADD CONSTRAINT approval_requests_org_project_run_id_command_id_key
                    UNIQUE USING INDEX approval_requests_org_project_run_id_command_id_key;
                """);

            // The migration transaction covers the entire platform schema and its security objects.
            foreach (var resource in new[] { "Functions", "Triggers", "Policies", "Grants", "ReferenceData" })
            {
                using var stream = typeof(InitialPlatformBaseline).Assembly.GetManifestResourceStream(
                    $"WionAgent.Database.Migrations.Sql.Baseline.{resource}.sql")
                    ?? throw new InvalidOperationException($"Missing baseline SQL resource {resource}.");
                using var reader = new StreamReader(stream);
                migrationBuilder.Sql(reader.ReadToEnd());
            }
        }

        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("The platform baseline cannot be downgraded.");
    }
}
