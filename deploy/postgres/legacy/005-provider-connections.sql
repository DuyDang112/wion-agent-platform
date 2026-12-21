-- v2.1: organization provider ownership; project MCP connection registry.
-- Apply as migration owner, with hosts stopped. No legacy project secret is promoted.
BEGIN;
CREATE TABLE execution.organization_model_providers (
    org uuid NOT NULL REFERENCES control.organizations(org),
    provider text NOT NULL CHECK(provider IN ('mock','openai','anthropic','local')),
    enabled boolean NOT NULL DEFAULT false,
    revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
    key_id text NOT NULL DEFAULT 'v1',
    encrypted bytea CHECK(encrypted IS NULL OR octet_length(encrypted) BETWEEN 29 AND 4124),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY(org,provider),
    CHECK(provider <> 'mock' OR encrypted IS NULL)
);
-- Existing mock grants remain usable. Real providers require org-admin configuration.
INSERT INTO execution.organization_model_providers(org,provider,enabled)
SELECT org,'mock',true FROM control.organizations ON CONFLICT DO NOTHING;
ALTER TABLE execution.organization_model_providers ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.organization_model_providers FORCE ROW LEVEL SECURITY;
CREATE POLICY org_provider_scope ON execution.organization_model_providers
 USING(org::text=current_setting('wion.org',true)) WITH CHECK(org::text=current_setting('wion.org',true));
GRANT SELECT ON execution.organization_model_providers TO wion_runtime,wion_control;
GRANT INSERT ON execution.organization_model_providers TO wion_control;
GRANT UPDATE(enabled,revision,key_id,encrypted,updated_at) ON execution.organization_model_providers TO wion_control;
REVOKE INSERT,UPDATE ON execution.provider_credentials FROM wion_control;
REVOKE SELECT ON execution.provider_credentials FROM wion_runtime;

ALTER TABLE execution.project_settings ADD COLUMN allow_anthropic boolean NOT NULL DEFAULT false;
ALTER TABLE execution.project_settings ADD COLUMN allow_local boolean NOT NULL DEFAULT false;
-- Existing provider default remains mock/openai; select additional adapters by explicit model pin.
-- Project-scoped MCP registry. Servers and tools are immutable; connections/permissions
-- are live revocation boundaries. All external URLs must match host egress configuration.
CREATE TABLE execution.mcp_servers (
    org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL,
    name text NOT NULL CHECK(length(name) BETWEEN 1 AND 128),
    endpoint text NOT NULL CHECK(length(endpoint) BETWEEN 1 AND 2048),
    server_kind text NOT NULL CHECK(server_kind IN ('internal','external')),
    token_endpoint text NOT NULL DEFAULT '',
    audience text NOT NULL DEFAULT '',
    scopes text NOT NULL DEFAULT '',
    authorization_endpoint text NOT NULL DEFAULT '',
    redirect_uri text NOT NULL DEFAULT '',
    PRIMARY KEY(org,project,id),
    FOREIGN KEY(org,project) REFERENCES execution.projects(org,project)
);
CREATE TABLE execution.mcp_connections (
    org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL, server_id uuid NOT NULL,
    auth_mode text NOT NULL CHECK(auth_mode IN ('bearer','client_credentials','token_exchange')),
    client_id text NOT NULL DEFAULT '',
    key_id text NOT NULL, encrypted bytea,
    expires_at timestamptz,
    enabled boolean NOT NULL DEFAULT false,
    revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
    PRIMARY KEY(org,project,id),
    FOREIGN KEY(org,project,server_id) REFERENCES execution.mcp_servers(org,project,id),
    CHECK(encrypted IS NULL OR octet_length(encrypted) BETWEEN 29 AND 4124),
    CHECK(NOT enabled OR encrypted IS NOT NULL)
);
CREATE TABLE execution.mcp_tools (
    org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL, connection_id uuid NOT NULL,
    capability_version uuid NOT NULL,
    remote_name text NOT NULL CHECK(length(remote_name) BETWEEN 1 AND 128),
    description text NOT NULL CHECK(length(description)<=2048),
    capability_json text NOT NULL CHECK(octet_length(capability_json) BETWEEN 1 AND 32768),
    digest text NOT NULL CHECK(digest=encode(sha256(convert_to(capability_json,'UTF8')),'hex')),
    PRIMARY KEY(org,project,id),
    UNIQUE(org,project,capability_version),
    FOREIGN KEY(org,project,connection_id) REFERENCES execution.mcp_connections(org,project,id)
);
CREATE TABLE execution.tool_permissions (
    org uuid NOT NULL, project uuid NOT NULL, tool_id uuid NOT NULL,
    enabled boolean NOT NULL DEFAULT false,
    revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
    PRIMARY KEY(org,project,tool_id),
    FOREIGN KEY(org,project,tool_id) REFERENCES execution.mcp_tools(org,project,id)
);
DO $$ DECLARE tbl text; BEGIN
 FOREACH tbl IN ARRAY ARRAY['mcp_servers','mcp_connections','mcp_tools','tool_permissions'] LOOP
   EXECUTE format('ALTER TABLE execution.%I ENABLE ROW LEVEL SECURITY',tbl);
   EXECUTE format('ALTER TABLE execution.%I FORCE ROW LEVEL SECURITY',tbl);
   EXECUTE format('CREATE POLICY project_scope ON execution.%I USING (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true)) WITH CHECK (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))',tbl);
 END LOOP;
END $$;
GRANT SELECT ON execution.mcp_servers,execution.mcp_connections,execution.mcp_tools,execution.tool_permissions TO wion_runtime,wion_control;
GRANT INSERT ON execution.mcp_servers,execution.mcp_connections,execution.mcp_tools,execution.tool_permissions TO wion_control;
GRANT UPDATE(enabled,revision,key_id,encrypted,expires_at) ON execution.mcp_connections TO wion_control;
GRANT UPDATE(enabled,revision) ON execution.tool_permissions TO wion_control;
CREATE TABLE execution.mcp_oauth_states (
    org uuid NOT NULL, project uuid NOT NULL, state_hash text NOT NULL,
    actor text NOT NULL, connection_id uuid NOT NULL, expected_revision bigint NOT NULL,
    key_id text NOT NULL, encrypted bytea NOT NULL CHECK(octet_length(encrypted) BETWEEN 29 AND 4124),
    expires_at timestamptz NOT NULL,
    PRIMARY KEY(org,project,state_hash),
    FOREIGN KEY(org,project,connection_id) REFERENCES execution.mcp_connections(org,project,id)
);
ALTER TABLE execution.mcp_oauth_states ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.mcp_oauth_states FORCE ROW LEVEL SECURITY;
CREATE POLICY project_scope ON execution.mcp_oauth_states
 USING(org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true))
 WITH CHECK(org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true));
GRANT SELECT,INSERT,DELETE ON execution.mcp_oauth_states TO wion_control;
CREATE INDEX mcp_oauth_expiry ON execution.mcp_oauth_states(org,project,expires_at);
COMMIT;
