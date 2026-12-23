using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Configurations;

internal static class IntegrationsMappings
{
    internal static void Configure(ModelBuilder model)
    {
        ConfigureHttpConnectionVersions(model.Entity<HttpConnectionVersionsRow>());
        ConfigureHttpConnections(model.Entity<HttpConnectionsRow>());
        ConfigureHttpOperationVersions(model.Entity<HttpOperationVersionsRow>());
        ConfigureMcpConnections(model.Entity<McpConnectionsRow>());
        ConfigureMcpOauthStates(model.Entity<McpOauthStatesRow>());
        ConfigureMcpServers(model.Entity<McpServersRow>());
        ConfigureMcpTools(model.Entity<McpToolsRow>());
        ConfigureOrganizationModelProviders(model.Entity<OrganizationModelProvidersRow>());
        ConfigureProviderCredentials(model.Entity<ProviderCredentialsRow>());
        ConfigureTaskPermissions(model.Entity<TaskPermissionsRow>());
        ConfigureTaskVersions(model.Entity<TaskVersionsRow>());
        ConfigureToolPermissions(model.Entity<ToolPermissionsRow>());
    }

    internal static void ConfigureHttpConnectionVersions(
        EntityTypeBuilder<HttpConnectionVersionsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("http_connection_versions", "execution", definition =>
        {
            definition.HasCheckConstraint("http_connection_versions_canonical_json_check",
                "((octet_length(canonical_json) >= 1) AND (octet_length(canonical_json) <= 16384))");
            definition.HasCheckConstraint("http_connection_versions_digest_check",
                "(digest ~ '^[0-9a-f]{64}$'::text)");
            definition.HasCheckConstraint("http_connection_versions_version_check",
                "(version > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.VersionId })
            .HasName("http_connection_versions_pkey");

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
        table.Property(row => row.ConnectionId)
            .HasColumnName("connection_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.Version)
            .HasColumnName("version")
            .HasColumnType("integer")
            .HasColumnOrder(5);
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.CanonicalJson)
            .HasColumnName("canonical_json")
            .HasColumnType("text")
            .HasColumnOrder(7);

        table.HasAlternateKey(row => new { row.Org, row.Project, row.ConnectionId, row.VersionId })
            .HasName("http_connection_versions_org_project_connection_id_version__key");

        table.HasAlternateKey(row => new { row.Org, row.Project, row.ConnectionId, row.Version })
            .HasName("http_connection_versions_org_project_connection_id_version_key");

        if (includeRelationships)
        {
            table.HasOne<HttpConnectionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ConnectionId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("http_connection_versions_org_project_connection_id_fkey");
        }
    }

    internal static void ConfigureHttpConnections(
        EntityTypeBuilder<HttpConnectionsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("http_connections", "execution", definition =>
        {
            definition.HasCheckConstraint("http_connections_check",
                "(((credential_version IS NULL) AND (credential_revision IS NULL) AND (credential_key IS NULL) AND (credential_cipher IS NULL)) OR ((credential_version IS NOT NULL) AND ((credential_revision >= 1) AND (credential_revision <= revision)) AND (credential_revision IS NOT NULL) AND (credential_key IS NOT NULL) AND (credential_cipher IS NOT NULL) AND ((octet_length(credential_cipher) >= 29) AND (octet_length(credential_cipher) <= 4124))))");
            definition.HasCheckConstraint("http_connections_name_check",
                "((length(name) >= 1) AND (length(name) <= 64))");
            definition.HasCheckConstraint("http_connections_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("http_connections_pkey");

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
        table.Property(row => row.CredentialVersion)
            .HasColumnName("credential_version")
            .HasColumnType("uuid")
            .HasColumnOrder(7);
        table.Property(row => row.CredentialRevision)
            .HasColumnName("credential_revision")
            .HasColumnType("bigint")
            .HasColumnOrder(8);
        table.Property(row => row.CredentialKey)
            .HasColumnName("credential_key")
            .HasColumnType("text")
            .HasColumnOrder(9);
        table.Property(row => row.CredentialCipher)
            .HasColumnName("credential_cipher")
            .HasColumnType("bytea")
            .HasColumnOrder(10);

        table.HasAlternateKey(row => new { row.Org, row.Project, row.Name })
            .HasName("http_connections_org_project_name_key");

        if (includeRelationships)
        {
            table.HasOne<ProjectsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("http_connections_org_project_fkey");

            table.HasOne<HttpConnectionVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.Id, row.CredentialVersion })
                .HasPrincipalKey(row => new { row.Org, row.Project, row.ConnectionId, row.VersionId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("http_connections_org_project_id_credential_version_fkey");
        }
    }

    internal static void ConfigureHttpOperationVersions(
        EntityTypeBuilder<HttpOperationVersionsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("http_operation_versions", "execution", definition =>
        {
            definition.HasCheckConstraint("http_operation_versions_canonical_json_check",
                "((octet_length(canonical_json) >= 1) AND (octet_length(canonical_json) <= 65536))");
            definition.HasCheckConstraint("http_operation_versions_digest_check",
                "(digest ~ '^[0-9a-f]{64}$'::text)");
            definition.HasCheckConstraint("http_operation_versions_name_check",
                "((length(name) >= 1) AND (length(name) <= 64))");
            definition.HasCheckConstraint("http_operation_versions_version_check",
                "(version > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.VersionId })
            .HasName("http_operation_versions_pkey");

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
        table.Property(row => row.ConnectionVersion)
            .HasColumnName("connection_version")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.Version)
            .HasColumnName("version")
            .HasColumnType("integer")
            .HasColumnOrder(6);
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.CanonicalJson)
            .HasColumnName("canonical_json")
            .HasColumnType("text")
            .HasColumnOrder(8);

        table.HasAlternateKey(row => new { row.Org, row.Project, row.ConnectionVersion, row.Name, row.Version })
            .HasName("http_operation_versions_org_project_connection_version_name_key");

        table.HasAlternateKey(row => new { row.Org, row.Project, row.ConnectionVersion, row.VersionId })
            .HasName("http_operation_versions_org_project_connection_version_vers_key");

        if (includeRelationships)
        {
            table.HasOne<HttpConnectionVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ConnectionVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("http_operation_versions_org_project_connection_version_fkey");
        }
    }

    internal static void ConfigureMcpConnections(
        EntityTypeBuilder<McpConnectionsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("mcp_connections", "execution", definition =>
        {
            definition.HasCheckConstraint("mcp_connections_auth_mode_check",
                "(auth_mode = ANY (ARRAY['bearer'::text, 'client_credentials'::text, 'token_exchange'::text]))");
            definition.HasCheckConstraint("mcp_connections_check",
                "((NOT enabled) OR (encrypted IS NOT NULL))");
            definition.HasCheckConstraint("mcp_connections_check1",
                "((oauth_refresh IS NULL) OR (enabled AND (auth_mode = 'bearer'::text) AND (expires_at IS NOT NULL)))");
            definition.HasCheckConstraint("mcp_connections_encrypted_check",
                "((encrypted IS NULL) OR ((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124)))");
            definition.HasCheckConstraint("mcp_connections_oauth_refresh_check",
                "((oauth_refresh IS NULL) OR ((octet_length(oauth_refresh) >= 29) AND (octet_length(oauth_refresh) <= 4124)))");
            definition.HasCheckConstraint("mcp_connections_refresh_generation_check",
                "(refresh_generation >= 0)");
            definition.HasCheckConstraint("mcp_connections_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("mcp_connections_pkey");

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
        table.Property(row => row.ServerId)
            .HasColumnName("server_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.AuthMode)
            .HasColumnName("auth_mode")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.ClientId)
            .HasColumnName("client_id")
            .HasColumnType("text")
            .HasColumnOrder(6)
            .HasDefaultValueSql("''::text");
        table.Property(row => row.KeyId)
            .HasColumnName("key_id")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.Encrypted)
            .HasColumnName("encrypted")
            .HasColumnType("bytea")
            .HasColumnOrder(8);
        table.Property(row => row.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(9);
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(10)
            .HasDefaultValueSql("false");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(11)
            .HasDefaultValueSql("1");
        table.Property(row => row.OauthRefresh)
            .HasColumnName("oauth_refresh")
            .HasColumnType("bytea")
            .HasColumnOrder(12);
        table.Property(row => row.RefreshGeneration)
            .HasColumnName("refresh_generation")
            .HasColumnType("bigint")
            .HasColumnOrder(13)
            .HasDefaultValueSql("0");
        table.Property(row => row.RefreshClaimed)
            .HasColumnName("refresh_claimed")
            .HasColumnType("boolean")
            .HasColumnOrder(14)
            .HasDefaultValueSql("false");

        if (includeRelationships)
        {
            table.HasOne<McpServersRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ServerId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("mcp_connections_org_project_server_id_fkey");
        }
    }

    internal static void ConfigureMcpOauthStates(
        EntityTypeBuilder<McpOauthStatesRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("mcp_oauth_states", "execution", definition =>
        {
            definition.HasCheckConstraint("mcp_oauth_states_encrypted_check",
                "((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.StateHash })
            .HasName("mcp_oauth_states_pkey");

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
        table.Property(row => row.StateHash)
            .HasColumnName("state_hash")
            .HasColumnType("text")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Actor)
            .HasColumnName("actor")
            .HasColumnType("text")
            .HasColumnOrder(4);
        table.Property(row => row.ConnectionId)
            .HasColumnName("connection_id")
            .HasColumnType("uuid")
            .HasColumnOrder(5);
        table.Property(row => row.ExpectedRevision)
            .HasColumnName("expected_revision")
            .HasColumnType("bigint")
            .HasColumnOrder(6);
        table.Property(row => row.KeyId)
            .HasColumnName("key_id")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.Encrypted)
            .HasColumnName("encrypted")
            .HasColumnType("bytea")
            .HasColumnOrder(8);
        table.Property(row => row.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(9);

        if (includeRelationships)
        {
            table.HasOne<McpConnectionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ConnectionId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("mcp_oauth_states_org_project_connection_id_fkey");

            table.HasIndex(row => new { row.Org, row.Project, row.ExpiresAt })
                .HasDatabaseName("mcp_oauth_expiry");
        }
    }

    internal static void ConfigureMcpServers(
        EntityTypeBuilder<McpServersRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("mcp_servers", "execution", definition =>
        {
            definition.HasCheckConstraint("mcp_servers_endpoint_check",
                "((length(endpoint) >= 1) AND (length(endpoint) <= 2048))");
            definition.HasCheckConstraint("mcp_servers_name_check",
                "((length(name) >= 1) AND (length(name) <= 128))");
            definition.HasCheckConstraint("mcp_servers_server_kind_check",
                "(server_kind = ANY (ARRAY['internal'::text, 'external'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("mcp_servers_pkey");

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
        table.Property(row => row.Endpoint)
            .HasColumnName("endpoint")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.ServerKind)
            .HasColumnName("server_kind")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.TokenEndpoint)
            .HasColumnName("token_endpoint")
            .HasColumnType("text")
            .HasColumnOrder(7)
            .HasDefaultValueSql("''::text");
        table.Property(row => row.Audience)
            .HasColumnName("audience")
            .HasColumnType("text")
            .HasColumnOrder(8)
            .HasDefaultValueSql("''::text");
        table.Property(row => row.Scopes)
            .HasColumnName("scopes")
            .HasColumnType("text")
            .HasColumnOrder(9)
            .HasDefaultValueSql("''::text");
        table.Property(row => row.AuthorizationEndpoint)
            .HasColumnName("authorization_endpoint")
            .HasColumnType("text")
            .HasColumnOrder(10)
            .HasDefaultValueSql("''::text");
        table.Property(row => row.RedirectUri)
            .HasColumnName("redirect_uri")
            .HasColumnType("text")
            .HasColumnOrder(11)
            .HasDefaultValueSql("''::text");

        if (includeRelationships)
        {
            table.HasOne<ProjectsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("mcp_servers_org_project_fkey");
        }
    }

    internal static void ConfigureMcpTools(
        EntityTypeBuilder<McpToolsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("mcp_tools", "execution", definition =>
        {
            definition.HasCheckConstraint("mcp_tools_capability_json_check",
                "((octet_length(capability_json) >= 1) AND (octet_length(capability_json) <= 32768))");
            definition.HasCheckConstraint("mcp_tools_check",
                "(digest = encode(sha256(convert_to(capability_json, 'UTF8'::name)), 'hex'::text))");
            definition.HasCheckConstraint("mcp_tools_description_check",
                "(length(description) <= 2048)");
            definition.HasCheckConstraint("mcp_tools_remote_name_check",
                "((length(remote_name) >= 1) AND (length(remote_name) <= 128))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Id })
            .HasName("mcp_tools_pkey");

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
        table.Property(row => row.ConnectionId)
            .HasColumnName("connection_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.CapabilityVersion)
            .HasColumnName("capability_version")
            .HasColumnType("uuid")
            .HasColumnOrder(5);
        table.Property(row => row.RemoteName)
            .HasColumnName("remote_name")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.Description)
            .HasColumnName("description")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.CapabilityJson)
            .HasColumnName("capability_json")
            .HasColumnType("text")
            .HasColumnOrder(8);
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(9);

        table.HasAlternateKey(row => new { row.Org, row.Project, row.CapabilityVersion })
            .HasName("mcp_tools_org_project_capability_version_key");

        if (includeRelationships)
        {
            table.HasOne<McpConnectionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ConnectionId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("mcp_tools_org_project_connection_id_fkey");
        }
    }

    internal static void ConfigureOrganizationModelProviders(
        EntityTypeBuilder<OrganizationModelProvidersRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("organization_model_providers", "execution", definition =>
        {
            definition.HasCheckConstraint("organization_model_providers_check",
                "((provider <> 'mock'::text) OR (encrypted IS NULL))");
            definition.HasCheckConstraint("organization_model_providers_encrypted_check",
                "((encrypted IS NULL) OR ((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124)))");
            definition.HasCheckConstraint("organization_model_providers_provider_check",
                "(provider = ANY (ARRAY['mock'::text, 'openai'::text, 'anthropic'::text, 'local'::text]))");
            definition.HasCheckConstraint("organization_model_providers_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Provider })
            .HasName("organization_model_providers_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Provider)
            .HasColumnName("provider")
            .HasColumnType("text")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(3)
            .HasDefaultValueSql("false");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(4)
            .HasDefaultValueSql("1");
        table.Property(row => row.KeyId)
            .HasColumnName("key_id")
            .HasColumnType("text")
            .HasColumnOrder(5)
            .HasDefaultValueSql("'v1'::text");
        table.Property(row => row.Encrypted)
            .HasColumnName("encrypted")
            .HasColumnType("bytea")
            .HasColumnOrder(6);
        table.Property(row => row.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(7)
            .HasDefaultValueSql("clock_timestamp()");

        if (includeRelationships)
        {
            table.HasOne<OrganizationsRow>().WithMany()
                .HasForeignKey(row => row.Org)
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("organization_model_providers_org_fkey");
        }
    }

    private static void ConfigureProviderCredentials(EntityTypeBuilder<ProviderCredentialsRow> table)
    {
        table.ToTable("provider_credentials", "execution", definition =>
        {
            definition.HasCheckConstraint("provider_credentials_check",
                "((enabled AND (encrypted IS NOT NULL) AND ((octet_length(encrypted) >= 29) AND (octet_length(encrypted) <= 4124))) OR ((NOT enabled) AND (encrypted IS NULL)))");
            definition.HasCheckConstraint("provider_credentials_provider_check",
                "(provider = 'openai'::text)");
            definition.HasCheckConstraint("provider_credentials_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.Provider })
            .HasName("provider_credentials_pkey");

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
        table.Property(row => row.Provider)
            .HasColumnName("provider")
            .HasColumnType("text")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(4);
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(5);
        table.Property(row => row.KeyId)
            .HasColumnName("key_id")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.Encrypted)
            .HasColumnName("encrypted")
            .HasColumnType("bytea")
            .HasColumnOrder(7);
        table.Property(row => row.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(8)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasOne<ProjectsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("provider_credentials_org_project_fkey");
    }

    internal static void ConfigureTaskPermissions(
        EntityTypeBuilder<TaskPermissionsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("task_permissions", "execution", definition =>
        {
            definition.HasCheckConstraint("task_permissions_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.CapabilityVersion })
            .HasName("task_permissions_pkey");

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
        table.Property(row => row.CapabilityVersion)
            .HasColumnName("capability_version")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(4)
            .HasDefaultValueSql("false");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(5)
            .HasDefaultValueSql("1");

        if (includeRelationships)
        {
            table.HasOne<TaskVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.CapabilityVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("task_permissions_org_project_capability_version_fkey");
        }
    }

    internal static void ConfigureTaskVersions(
        EntityTypeBuilder<TaskVersionsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("task_versions", "execution", definition =>
        {
            definition.HasCheckConstraint("task_versions_check",
                "(((kind = 'http'::text) AND (connection_version IS NOT NULL) AND (operation_version IS NOT NULL)) OR ((kind <> 'http'::text) AND (connection_version IS NULL) AND (operation_version IS NULL)))");
            definition.HasCheckConstraint("task_versions_draft_revision_check",
                "(draft_revision > 0)");
            definition.HasCheckConstraint("task_versions_kind_check",
                "(kind = ANY (ARRAY['http'::text, 'rule'::text, 'decision'::text, 'transform'::text, 'validation'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.CapabilityVersion })
            .HasName("task_versions_pkey");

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
        table.Property(row => row.CapabilityVersion)
            .HasColumnName("capability_version")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.TaskId)
            .HasColumnName("task_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.DraftRevision)
            .HasColumnName("draft_revision")
            .HasColumnType("bigint")
            .HasColumnOrder(5);
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.ConnectionVersion)
            .HasColumnName("connection_version")
            .HasColumnType("uuid")
            .HasColumnOrder(7);
        table.Property(row => row.OperationVersion)
            .HasColumnName("operation_version")
            .HasColumnType("uuid")
            .HasColumnOrder(8);

        if (includeRelationships)
        {
            table.HasOne<PublishedVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.CapabilityVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("task_versions_org_project_capability_version_fkey");

            table.HasOne<HttpOperationVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ConnectionVersion, row.OperationVersion })
                .HasPrincipalKey(row => new { row.Org, row.Project, row.ConnectionVersion, row.VersionId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("task_versions_org_project_connection_version_operation_ver_fkey");

            table.HasOne<DraftsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.TaskId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("task_versions_org_project_task_id_fkey");

            table.HasIndex(row => new { row.Org, row.Project, row.TaskId, row.CapabilityVersion })
                .HasDatabaseName("task_versions_by_task");
        }
    }

    internal static void ConfigureToolPermissions(
        EntityTypeBuilder<ToolPermissionsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("tool_permissions", "execution", definition =>
        {
            definition.HasCheckConstraint("tool_permissions_revision_check",
                "(revision > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.ToolId })
            .HasName("tool_permissions_pkey");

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
        table.Property(row => row.ToolId)
            .HasColumnName("tool_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(4)
            .HasDefaultValueSql("false");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(5)
            .HasDefaultValueSql("1");

        if (includeRelationships)
        {
            table.HasOne<McpToolsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.ToolId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("tool_permissions_org_project_tool_id_fkey");
        }
    }
}
