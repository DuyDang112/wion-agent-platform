-- Fresh installation only; apply consolidated scripts in lexical order.
-- Original schema stages retained in dependency order.

-- ============================================================================
-- EXECUTION
-- ============================================================================
-- Core tables. Fresh install; later sections add encryption and scoped authorization.
CREATE SCHEMA IF NOT EXISTS execution;
CREATE TABLE execution.runs (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL,
    deployment_id uuid NOT NULL, manifest_digest text NOT NULL,
    admission_fingerprint text NOT NULL,
    status text NOT NULL CHECK (status IN ('running','completed','failed','needs_reconciliation')),
    budget_limit numeric(20,8) NOT NULL CHECK (budget_limit >= 0),
    reserved_usd numeric(20,8) NOT NULL DEFAULT 0 CHECK (reserved_usd >= 0),
    spent_usd numeric(20,8) NOT NULL DEFAULT 0 CHECK (spent_usd >= 0),
    blocked boolean NOT NULL DEFAULT false,
    result_json text,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    finished_at timestamptz,
    PRIMARY KEY(org,project,run_id)
);
CREATE TABLE execution.artifacts (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL,
    artifact_id uuid NOT NULL, digest text NOT NULL, size_bytes integer NOT NULL CHECK(size_bytes BETWEEN 1 AND 16384),
    kind text NOT NULL CHECK(kind IN ('input','tool_output','model_input','candidate')),
    body text NOT NULL CHECK(octet_length(body)=size_bytes),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY(org,project,run_id,artifact_id),
    FOREIGN KEY(org,project,run_id) REFERENCES execution.runs(org,project,run_id)
);
CREATE TABLE execution.model_calls (
    org uuid NOT NULL, project uuid NOT NULL, run_id uuid NOT NULL, call_id uuid NOT NULL,
    invocation_id uuid NOT NULL, fingerprint text NOT NULL, fence uuid NOT NULL,
    price_version uuid NOT NULL, quote_json text NOT NULL,
    state text NOT NULL CHECK(state IN ('Dispatching','UnknownOutcome','Succeeded','Failed')),
    accounting text NOT NULL CHECK(accounting IN ('reserved','pending','settled','released')),
    reserved_usd numeric(20,8) NOT NULL CHECK(reserved_usd >= 0),
    actual_usd numeric(20,8) CHECK(actual_usd >= 0),
    result_json text, failure_json text,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(), finalized_at timestamptz,
    PRIMARY KEY(org,project,run_id,call_id),
    FOREIGN KEY(org,project,run_id) REFERENCES execution.runs(org,project,run_id)
);
CREATE INDEX model_calls_pending ON execution.model_calls(created_at) WHERE accounting IN ('reserved','pending');

-- ============================================================================
-- EXECUTION HARDENING
-- ============================================================================
-- Build the final execution foundation: scoped projects, publication, crypto and durable accounting.
-- Initialization requires empty run tables; existing environments use the versioned upgrade path.
BEGIN;
DO $$ BEGIN
  IF EXISTS(SELECT 1 FROM execution.runs) THEN
    RAISE EXCEPTION 'v1.2 requires a fresh database; do not migrate active v1.1 runs';
  END IF;
END $$;
ALTER TABLE execution.runs DROP CONSTRAINT runs_status_check;
ALTER TABLE execution.runs ADD CONSTRAINT runs_status_check CHECK(status IN
 ('accepted','running','cancel_requested','completed','failed','needs_reconciliation','canceled'));
ALTER TABLE execution.runs ADD COLUMN start_json text NOT NULL;
ALTER TABLE execution.runs ADD COLUMN temporal_run_id text;
ALTER TABLE execution.runs ADD COLUMN revision bigint NOT NULL DEFAULT 0;
ALTER TABLE execution.runs ADD COLUMN cancel_command uuid;
ALTER TABLE execution.runs ADD COLUMN projection_checked_at timestamptz;
ALTER TABLE execution.artifacts DROP COLUMN body;
ALTER TABLE execution.artifacts ADD COLUMN cipher bytea NOT NULL;
ALTER TABLE execution.artifacts ADD COLUMN key_id text NOT NULL;
ALTER TABLE execution.artifacts ADD CONSTRAINT cipher_bound CHECK(octet_length(cipher)=size_bytes+28);
ALTER TABLE execution.artifacts ADD COLUMN expires_at timestamptz;
ALTER TABLE execution.model_calls ADD COLUMN reconciliation_evidence text;
ALTER TABLE execution.model_calls ADD COLUMN dispatch_attempt integer NOT NULL CHECK(dispatch_attempt>0);

CREATE TABLE execution.projects(org uuid NOT NULL, project uuid NOT NULL, active boolean NOT NULL DEFAULT true, PRIMARY KEY(org,project));
CREATE TABLE execution.budget_accounts(
 org uuid NOT NULL, account uuid NOT NULL, kind text NOT NULL CHECK(kind IN ('org','project')),
 limit_usd numeric(20,8) NOT NULL CHECK(limit_usd>=0),
 reserved_usd numeric(20,8) NOT NULL DEFAULT 0 CHECK(reserved_usd>=0),
 spent_usd numeric(20,8) NOT NULL DEFAULT 0 CHECK(spent_usd>=0),
 blocked boolean NOT NULL DEFAULT false,
 PRIMARY KEY(org,kind,account));
CREATE TABLE execution.published_versions(org uuid NOT NULL,project uuid NOT NULL,version_id uuid NOT NULL,
 kind text NOT NULL CHECK(kind IN ('agent','model','policy','tool','price')),
 digest text NOT NULL, canonical_json text NOT NULL CHECK(octet_length(canonical_json)<=65536),
 published_at timestamptz NOT NULL DEFAULT clock_timestamp(), PRIMARY KEY(org,project,version_id));
CREATE TABLE execution.deployments(org uuid NOT NULL,project uuid NOT NULL,deployment_id uuid NOT NULL,
 digest text NOT NULL, canonical_json text NOT NULL CHECK(octet_length(canonical_json)<=65536),
 published_at timestamptz NOT NULL DEFAULT clock_timestamp(), PRIMARY KEY(org,project,deployment_id));
CREATE TABLE execution.deployment_access(org uuid NOT NULL,project uuid NOT NULL,deployment_id uuid NOT NULL,
 enabled boolean NOT NULL DEFAULT true, PRIMARY KEY(org,project,deployment_id),
 FOREIGN KEY(org,project,deployment_id) REFERENCES execution.deployments(org,project,deployment_id));
CREATE TABLE execution.worker_credentials(org uuid NOT NULL,project uuid NOT NULL,pool text NOT NULL
 CHECK(pool IN ('agent','tool','workflow','operator')), token_hash text NOT NULL, enabled boolean NOT NULL DEFAULT true,
 PRIMARY KEY(org,project,pool));
CREATE TABLE execution.activity_leases(org uuid NOT NULL,project uuid NOT NULL,run_id uuid NOT NULL,
 activity_id text NOT NULL, invocation_id uuid NOT NULL, step_key text NOT NULL, attempt integer NOT NULL CHECK(attempt>0),
 workflow_run_id text NOT NULL, pool text NOT NULL, worker_id text NOT NULL, fence uuid NOT NULL,
 expires_at timestamptz NOT NULL, PRIMARY KEY(org,project,run_id,activity_id),
 FOREIGN KEY(org,project,run_id) REFERENCES execution.runs(org,project,run_id));
CREATE TABLE execution.usage_ledger(org uuid NOT NULL,project uuid NOT NULL,run_id uuid NOT NULL,call_id uuid NOT NULL,
 event_type text NOT NULL CHECK(event_type IN ('reserve','settle','release','pending','reconcile')),
 reserved_delta numeric(20,8) NOT NULL, spent_delta numeric(20,8) NOT NULL,
 price_version uuid NOT NULL, evidence text, created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
 PRIMARY KEY(org,project,run_id,call_id,event_type),
 FOREIGN KEY(org,project,run_id,call_id) REFERENCES execution.model_calls(org,project,run_id,call_id));
CREATE TABLE execution.outbox(org uuid NOT NULL,project uuid NOT NULL,run_id uuid NOT NULL,
 command_id uuid NOT NULL, kind text NOT NULL CHECK(kind IN ('start','cancel')),
 sequence_no integer NOT NULL, state text NOT NULL DEFAULT 'pending' CHECK(state IN ('pending','sent','dead')),
 lease uuid, lease_until timestamptz, attempts integer NOT NULL DEFAULT 0,
 next_attempt timestamptz NOT NULL DEFAULT clock_timestamp(), created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
 last_error text, PRIMARY KEY(org,project,run_id,command_id), UNIQUE(org,project,run_id,sequence_no),
 FOREIGN KEY(org,project,run_id) REFERENCES execution.runs(org,project,run_id));
CREATE INDEX outbox_pending ON execution.outbox(org,project,next_attempt) WHERE state='pending';
CREATE INDEX runs_projection ON execution.runs(org,project,status,created_at);
-- Immutable published data and append-only ledger. Runtime roles may insert but cannot update/delete.
CREATE FUNCTION execution.deny_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN RAISE EXCEPTION 'immutable execution record'; END $$;
CREATE TRIGGER immutable_version BEFORE UPDATE OR DELETE ON execution.published_versions FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();
CREATE TRIGGER immutable_deployment BEFORE UPDATE OR DELETE ON execution.deployments FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();
CREATE TRIGGER immutable_ledger BEFORE UPDATE OR DELETE ON execution.usage_ledger FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

-- RLS protects scoped applications from accidental cross-tenant access. DB credentials are trusted infra.
-- Scope settings are set for every connection and reset by Npgsql pool on close. No unscoped application query.
DO $$ DECLARE tab text; BEGIN
 FOREACH tab IN ARRAY ARRAY['runs','artifacts','model_calls','projects','published_versions','deployments','deployment_access','worker_credentials','activity_leases','usage_ledger','outbox'] LOOP
 EXECUTE format('ALTER TABLE execution.%I ENABLE ROW LEVEL SECURITY',tab);
 EXECUTE format('ALTER TABLE execution.%I FORCE ROW LEVEL SECURITY',tab);
 EXECUTE format('CREATE POLICY tenant_scope ON execution.%I USING (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true)) WITH CHECK (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))',tab);
 END LOOP;
END $$;
ALTER TABLE execution.budget_accounts ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.budget_accounts FORCE ROW LEVEL SECURITY;
CREATE POLICY budget_scope ON execution.budget_accounts USING
 (org::text=current_setting('wion.org',true) AND (kind='org' AND account=org OR kind='project' AND account::text=current_setting('wion.project',true)))
 WITH CHECK (org::text=current_setting('wion.org',true) AND (kind='org' AND account=org OR kind='project' AND account::text=current_setting('wion.project',true)));
-- Separate non-owner runtime role, password is local demo only; replace with distinct managed credentials.
DO $$ BEGIN
 IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='wion_runtime') THEN
  CREATE ROLE wion_runtime LOGIN PASSWORD 'wion-runtime-local' NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB;
 END IF;
END $$;
GRANT USAGE ON SCHEMA execution TO wion_runtime;
GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA execution TO wion_runtime;
REVOKE UPDATE ON execution.published_versions, execution.deployments, execution.usage_ledger FROM wion_runtime;
REVOKE INSERT, UPDATE ON execution.projects, execution.worker_credentials, execution.deployment_access, execution.published_versions, execution.deployments FROM wion_runtime;
REVOKE INSERT, UPDATE ON execution.budget_accounts FROM wion_runtime;
GRANT UPDATE(reserved_usd,spent_usd,blocked) ON execution.budget_accounts TO wion_runtime;
COMMIT;
