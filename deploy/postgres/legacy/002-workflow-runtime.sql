-- Fresh installation only; apply consolidated scripts in lexical order.
-- Original schema stages retained in dependency order.

-- ============================================================================
-- DYNAMIC WORKFLOWS
-- ============================================================================
-- Additive v1.3. Fresh local Compose DB recommended; no change to v2 workflow history.
BEGIN;
ALTER TABLE execution.runs ADD COLUMN dynamic_next text;
ALTER TABLE execution.worker_credentials DROP CONSTRAINT worker_credentials_pool_check;
ALTER TABLE execution.worker_credentials ADD CONSTRAINT worker_credentials_pool_check
    CHECK(pool IN ('agent','tool','workflow','operator','activity'));
ALTER TABLE execution.published_versions DROP CONSTRAINT published_versions_kind_check;
ALTER TABLE execution.published_versions ADD CONSTRAINT published_versions_kind_check
    CHECK(kind IN ('agent','model','policy','tool','price','capability','workflow'));
CREATE TABLE execution.definition_keys (
    org uuid NOT NULL, project uuid NOT NULL, kind text NOT NULL,
    name text NOT NULL, version integer NOT NULL CHECK(version>0),
    version_id uuid NOT NULL, digest text NOT NULL,
    PRIMARY KEY(org, project, kind, name, version),
    FOREIGN KEY(org, project, version_id) REFERENCES execution.published_versions(org,project,version_id)
);
CREATE TRIGGER immutable_definition_key BEFORE UPDATE OR DELETE ON execution.definition_keys
    FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();
CREATE TABLE execution.step_executions (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL,
    node_id text NOT NULL, invocation_id uuid NOT NULL, attempt integer NOT NULL CHECK(attempt>0),
    capability_version uuid, input_ref text NOT NULL, result_json text,
    state text NOT NULL CHECK(state IN ('running','completed','failed','needs_reconciliation','canceled')),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(), finished_at timestamptz,
    PRIMARY KEY(org,project,run_id,node_id),
    UNIQUE(org,project,run_id,invocation_id),
    FOREIGN KEY(org,project,run_id) REFERENCES execution.runs(org,project,run_id)
);
DO $$ DECLARE tab text; BEGIN
 FOREACH tab IN ARRAY ARRAY['definition_keys','step_executions'] LOOP
 EXECUTE format('ALTER TABLE execution.%I ENABLE ROW LEVEL SECURITY',tab);
 EXECUTE format('ALTER TABLE execution.%I FORCE ROW LEVEL SECURITY',tab);
 EXECUTE format('CREATE POLICY tenant_scope ON execution.%I USING (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true)) WITH CHECK (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))',tab);
 END LOOP;
END $$;
GRANT SELECT ON execution.definition_keys TO wion_runtime;
GRANT SELECT,INSERT,UPDATE ON execution.step_executions TO wion_runtime;
COMMIT;

-- ============================================================================
-- WORKFLOW ORCHESTRATION
-- ============================================================================
-- Additive v1.4. Existing immutable graphs retain their original canonical bytes.
BEGIN;
ALTER TABLE execution.artifacts DROP CONSTRAINT artifacts_kind_check;
ALTER TABLE execution.artifacts ADD CONSTRAINT artifacts_kind_check
    CHECK(kind IN ('input','model_input','candidate','tool_output','mapped_output'));
CREATE TABLE execution.approval_requests (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL, node_id text NOT NULL,
    deadline timestamptz NOT NULL,
    decision text CHECK(decision IN ('approve','reject','timeout')),
    command_id uuid,
    decided_at timestamptz,
    PRIMARY KEY (org,project,run_id,node_id),
    UNIQUE (org,project,run_id,command_id),
    FOREIGN KEY (org,project,run_id,node_id)
        REFERENCES execution.step_executions(org,project,run_id,node_id),
    CHECK ((decision IS NULL AND command_id IS NULL AND decided_at IS NULL)
        OR (decision='timeout' AND command_id IS NULL AND decided_at IS NOT NULL)
        OR (decision IN ('approve','reject') AND command_id IS NOT NULL AND decided_at IS NOT NULL))
);
ALTER TABLE execution.approval_requests ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.approval_requests FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_scope ON execution.approval_requests
USING (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true))
WITH CHECK (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true));
GRANT SELECT,INSERT,UPDATE ON execution.approval_requests TO wion_runtime;
COMMIT;

-- ============================================================================
-- CONNECTORS AND DISPATCH
-- ============================================================================
-- v1.5, apply after draining old worker versions and migrating the database.
BEGIN;
ALTER TABLE execution.worker_credentials DROP CONSTRAINT worker_credentials_pool_check;
ALTER TABLE execution.worker_credentials ADD CONSTRAINT worker_credentials_pool_check
  CHECK(pool IN ('agent','tool','workflow','operator','activity','dispatch'));
ALTER TABLE execution.outbox DROP CONSTRAINT outbox_kind_check;
ALTER TABLE execution.outbox ADD CONSTRAINT outbox_kind_check
  CHECK(kind IN ('start','cancel','approval_signal','approval_update'));

ALTER TABLE execution.runs ADD COLUMN projection_lease uuid, ADD COLUMN projection_lease_until timestamptz;

CREATE TABLE execution.tool_calls (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL, node_id text NOT NULL,
    invocation_id uuid NOT NULL, capability_version uuid NOT NULL, input_digest text NOT NULL,
    handler_key text NOT NULL, mutation boolean NOT NULL, dispatch_attempt integer NOT NULL,
    state text NOT NULL CHECK(state IN ('dispatching','confirmed','unknown')),
    output_ref text, created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    finished_at timestamptz,
    PRIMARY KEY(org,project,run_id,node_id),
    FOREIGN KEY(org,project,run_id,node_id) REFERENCES execution.step_executions(org,project,run_id,node_id),
    CHECK((state='confirmed')=(output_ref IS NOT NULL))
);
ALTER TABLE execution.tool_calls ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.tool_calls FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_scope ON execution.tool_calls
USING (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true))
WITH CHECK (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true));
GRANT SELECT,INSERT,UPDATE ON execution.tool_calls TO wion_runtime;
COMMIT;

-- ============================================================================
-- AGENT CONTEXT
-- ============================================================================
-- v1.6: immutable documents are pinned in the capability definition; access may be revoked independently.
BEGIN;
ALTER TABLE execution.published_versions DROP CONSTRAINT published_versions_kind_check;
ALTER TABLE execution.published_versions ADD CONSTRAINT published_versions_kind_check
  CHECK(kind IN ('agent','model','policy','tool','price','capability','workflow','knowledge'));
CREATE TABLE execution.knowledge_access (
    org uuid NOT NULL, project uuid NOT NULL, deployment_id uuid NOT NULL,
    document_version uuid NOT NULL, digest text NOT NULL,
    enabled boolean NOT NULL DEFAULT true,
    PRIMARY KEY(org,project,deployment_id,document_version),
    FOREIGN KEY(org,project,deployment_id) REFERENCES execution.deployments(org,project,deployment_id),
    FOREIGN KEY(org,project,document_version) REFERENCES execution.published_versions(org,project,version_id)
);
ALTER TABLE execution.knowledge_access ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.knowledge_access FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_scope ON execution.knowledge_access
USING (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true))
WITH CHECK (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true));
GRANT SELECT ON execution.knowledge_access TO wion_runtime;
ALTER TABLE execution.artifacts DROP CONSTRAINT artifacts_kind_check;
ALTER TABLE execution.artifacts ADD CONSTRAINT artifacts_kind_check
  CHECK(kind IN ('input','tool_output','model_input','candidate','mapped_output','agent_context'));
COMMIT;

-- ============================================================================
-- CONVERSATION MEMORY
-- ============================================================================
-- Operator-created, deployment-bound consent namespace. No payload text in this table.
BEGIN;
CREATE TABLE execution.agent_conversations (
    org uuid NOT NULL, project uuid NOT NULL, conversation_id uuid NOT NULL, deployment_id uuid NOT NULL,
    consent boolean NOT NULL DEFAULT true, expires_at timestamptz NOT NULL,
    revision bigint NOT NULL DEFAULT 0, latest_run_id uuid, latest_ref text,
    PRIMARY KEY(org,project,conversation_id),
    FOREIGN KEY(org,project,deployment_id) REFERENCES execution.deployments(org,project,deployment_id),
    FOREIGN KEY(org,project,latest_run_id) REFERENCES execution.runs(org,project,run_id),
    CHECK((latest_run_id IS NULL)=(latest_ref IS NULL))
);
CREATE TABLE execution.run_conversations (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL, conversation_id uuid NOT NULL,
    pinned_revision bigint NOT NULL, prior_run_id uuid, prior_ref text,
    state text NOT NULL DEFAULT 'pinned' CHECK(state IN ('pinned','saved','skipped')),
    PRIMARY KEY(org,project,run_id),
    FOREIGN KEY(org,project,run_id) REFERENCES execution.runs(org,project,run_id),
    FOREIGN KEY(org,project,conversation_id) REFERENCES execution.agent_conversations(org,project,conversation_id),
    FOREIGN KEY(org,project,prior_run_id) REFERENCES execution.runs(org,project,run_id),
    CHECK((prior_run_id IS NULL)=(prior_ref IS NULL))
);
DO $$ DECLARE t text; BEGIN
  FOREACH t IN ARRAY ARRAY['agent_conversations','run_conversations'] LOOP
    EXECUTE format('ALTER TABLE execution.%I ENABLE ROW LEVEL SECURITY', t);
    EXECUTE format('ALTER TABLE execution.%I FORCE ROW LEVEL SECURITY', t);
    EXECUTE format('CREATE POLICY tenant_scope ON execution.%I USING (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true)) WITH CHECK (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))', t);
    EXECUTE format('GRANT SELECT,INSERT,UPDATE ON execution.%I TO wion_runtime', t);
  END LOOP;
END $$;
COMMIT;

-- ============================================================================
-- TOOL RECONCILIATION
-- ============================================================================
-- Operator attestation only. Preserve the unknown receipt and never create another send permit.
BEGIN;
CREATE TABLE execution.tool_reconciliation (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL, node_id text NOT NULL,
    outcome text NOT NULL CHECK(outcome IN ('confirmed_effect','no_effect')),
    evidence_digest text NOT NULL, created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY(org,project,run_id,node_id),
    FOREIGN KEY(org,project,run_id,node_id) REFERENCES execution.tool_calls(org,project,run_id,node_id)
);
ALTER TABLE execution.tool_reconciliation ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.tool_reconciliation FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_scope ON execution.tool_reconciliation
USING (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true))
WITH CHECK (org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true));
GRANT SELECT,INSERT ON execution.tool_reconciliation TO wion_runtime;
CREATE TRIGGER immutable_tool_reconciliation BEFORE UPDATE OR DELETE ON execution.tool_reconciliation
FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();
COMMIT;
