-- Fresh installation only; apply consolidated scripts in lexical order.
-- Original schema stages retained in dependency order.

-- ============================================================================
-- CONTROL PLANE
-- ============================================================================
-- Additive Control Plane schema: mutable drafts, immutable publication/audit.
BEGIN;
CREATE SCHEMA control;
CREATE TABLE control.drafts (
  org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL,
  kind text NOT NULL CHECK(kind IN ('workflow','agent')),
  name text NOT NULL CHECK(length(name) BETWEEN 1 AND 128),
  body text NOT NULL CHECK(octet_length(body)<=65536),
  revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
  archived boolean NOT NULL DEFAULT false,
  published_deployment uuid, published_revision bigint,
  updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  PRIMARY KEY(org,project,id),
  FOREIGN KEY(org,project) REFERENCES execution.projects(org,project),
  FOREIGN KEY(org,project,published_deployment) REFERENCES execution.deployments(org,project,deployment_id)
);
CREATE INDEX drafts_list ON control.drafts(org,project,kind,updated_at DESC,id);
CREATE TABLE control.audit (
  org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL,
  actor text NOT NULL CHECK(length(actor) BETWEEN 1 AND 256),
  action text NOT NULL, target_id uuid NOT NULL, revision bigint,
  created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  PRIMARY KEY(org,project,id)
);
CREATE INDEX control_audit_list ON control.audit(org,project,created_at DESC,id);
CREATE TRIGGER immutable_control_audit BEFORE UPDATE OR DELETE ON control.audit
  FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();
DO $$ DECLARE t text; BEGIN
  FOREACH t IN ARRAY ARRAY['drafts','audit'] LOOP
    EXECUTE format('ALTER TABLE control.%I ENABLE ROW LEVEL SECURITY',t);
    EXECUTE format('ALTER TABLE control.%I FORCE ROW LEVEL SECURITY',t);
    EXECUTE format('CREATE POLICY tenant_scope ON control.%I USING (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true)) WITH CHECK (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))',t);
  END LOOP;
  IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='wion_control') THEN
    CREATE ROLE wion_control LOGIN PASSWORD 'wion-control-local' NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB;
  END IF;
END $$;
GRANT USAGE ON SCHEMA control,execution TO wion_control;
GRANT SELECT,INSERT,UPDATE ON control.drafts TO wion_control;
GRANT SELECT,INSERT ON control.audit TO wion_control;
GRANT SELECT ON execution.projects,execution.published_versions,execution.deployments,execution.definition_keys,
  execution.deployment_access,execution.knowledge_access,execution.runs TO wion_control;
GRANT SELECT ON execution.budget_accounts,execution.usage_ledger,execution.agent_conversations TO wion_control;
GRANT INSERT ON execution.published_versions,execution.deployments,execution.definition_keys,execution.deployment_access,execution.knowledge_access TO wion_control;
GRANT UPDATE(enabled) ON execution.deployment_access,execution.knowledge_access TO wion_control;
COMMIT;

-- ============================================================================
-- MULTI TENANT
-- ============================================================================
-- Additive v1.8 tenancy directory. Apply as migration owner with BYPASSRLS.
BEGIN;
CREATE TABLE control.organizations (
 org uuid PRIMARY KEY CHECK(org <> '00000000-0000-0000-0000-000000000000'),
 name text NOT NULL CHECK(length(name) BETWEEN 1 AND 128),
 created_at timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE TABLE control.project_directory (
 org uuid NOT NULL REFERENCES control.organizations, project uuid NOT NULL,
 name text NOT NULL CHECK(length(name) BETWEEN 1 AND 128),
 created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
 PRIMARY KEY(org,project), FOREIGN KEY(org,project) REFERENCES execution.projects(org,project)
);
CREATE TABLE control.org_members (
 org uuid NOT NULL REFERENCES control.organizations, subject text NOT NULL CHECK(length(subject) BETWEEN 1 AND 256),
 role text NOT NULL CHECK(role IN ('admin','member')), PRIMARY KEY(org,subject)
);
CREATE TABLE control.project_members (
 org uuid NOT NULL, project uuid NOT NULL, subject text NOT NULL CHECK(length(subject) BETWEEN 1 AND 256),
 role text NOT NULL CHECK(role IN ('admin','reader','editor','publisher','operator')),
 PRIMARY KEY(org,project,subject),
 FOREIGN KEY(org,project) REFERENCES control.project_directory(org,project)
);
CREATE INDEX org_member_subject ON control.org_members(subject,org);
CREATE INDEX project_member_subject ON control.project_members(subject,org,project);
CREATE TABLE execution.project_settings (
 org uuid NOT NULL, project uuid NOT NULL, revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
 admissions_enabled boolean NOT NULL DEFAULT true,
 allow_mock boolean NOT NULL DEFAULT true, allow_openai boolean NOT NULL DEFAULT true,
 default_provider text NOT NULL DEFAULT 'mock' CHECK(default_provider IN ('mock','openai')),
 allow_mutations boolean NOT NULL DEFAULT true,
 max_run_budget_usd numeric(20,8) NOT NULL DEFAULT 100 CHECK(max_run_budget_usd BETWEEN 0 AND 100),
 max_active_runs integer NOT NULL DEFAULT 10000 CHECK(max_active_runs BETWEEN 1 AND 10000),
 CHECK((default_provider='mock' AND allow_mock) OR (default_provider='openai' AND allow_openai)),
 PRIMARY KEY(org,project), FOREIGN KEY(org,project) REFERENCES execution.projects(org,project)
);
CREATE INDEX IF NOT EXISTS active_runs_per_project ON execution.runs(org,project) WHERE status IN ('accepted','running','cancel_requested');
INSERT INTO control.organizations(org,name) SELECT DISTINCT org,'Organization '||org::text FROM execution.projects;
INSERT INTO control.project_directory(org,project,name) SELECT org,project,'Project '||project::text FROM execution.projects;
INSERT INTO execution.project_settings(org,project) SELECT org,project FROM execution.projects;
CREATE FUNCTION execution.seed_project_settings() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,execution AS $$
BEGIN
 INSERT INTO execution.project_settings(org,project) VALUES(NEW.org,NEW.project);
 RETURN NEW;
END $$;
CREATE TRIGGER seed_project_settings AFTER INSERT ON execution.projects
FOR EACH ROW EXECUTE FUNCTION execution.seed_project_settings();
REVOKE ALL ON FUNCTION execution.seed_project_settings() FROM PUBLIC;
CREATE TABLE execution.worker_pool_templates (
 pool text PRIMARY KEY CHECK(pool IN ('agent','tool','workflow','operator','dispatch','activity')),
 token_hash text NOT NULL CHECK(length(token_hash)=64)
);
CREATE TABLE control.bootstrap_receipts (
 org uuid NOT NULL, project uuid NOT NULL, PRIMARY KEY(org,project),
 FOREIGN KEY(org,project) REFERENCES control.project_directory(org,project)
);
DO $$ DECLARE t text; BEGIN
 FOREACH t IN ARRAY ARRAY['organizations','project_directory','org_members','project_members','bootstrap_receipts'] LOOP
  EXECUTE format('ALTER TABLE control.%I ENABLE ROW LEVEL SECURITY',t);
  EXECUTE format('ALTER TABLE control.%I FORCE ROW LEVEL SECURITY',t);
  EXECUTE format('CREATE POLICY directory_scope ON control.%I USING (org::text=current_setting(''wion.org'',true)) WITH CHECK (org::text=current_setting(''wion.org'',true))',t);
 END LOOP;
END $$;
ALTER TABLE execution.project_settings ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.project_settings FORCE ROW LEVEL SECURITY;
CREATE POLICY settings_scope ON execution.project_settings
USING(org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true))
WITH CHECK(org::text=current_setting('wion.org',true) AND project::text=current_setting('wion.project',true));
GRANT SELECT,INSERT,UPDATE ON control.organizations,control.project_directory TO wion_control;
GRANT SELECT,INSERT,UPDATE,DELETE ON control.org_members,control.project_members TO wion_control;
GRANT SELECT,UPDATE ON execution.project_settings TO wion_control;
GRANT SELECT ON execution.project_settings TO wion_runtime;
GRANT INSERT ON execution.projects,execution.budget_accounts TO wion_control;
GRANT UPDATE(limit_usd) ON execution.budget_accounts TO wion_control;
CREATE FUNCTION control.list_organizations(p_subject text,p_offset integer,p_limit integer)
RETURNS TABLE(org uuid,name text,created_at timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,control AS $$
 SELECT o.org,o.name,o.created_at FROM control.organizations o
 WHERE EXISTS(SELECT 1 FROM control.org_members m WHERE m.org=o.org AND m.subject=p_subject)
 OR EXISTS(SELECT 1 FROM control.project_members m WHERE m.org=o.org AND m.subject=p_subject)
 ORDER BY o.org OFFSET greatest(0,p_offset) LIMIT least(100,greatest(1,p_limit))
$$;
REVOKE ALL ON FUNCTION control.list_organizations(text,integer,integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION control.list_organizations(text,integer,integer) TO wion_control;
CREATE FUNCTION execution.discover_projects(p_pool text,p_hash text)
RETURNS TABLE(org uuid,project uuid)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,execution AS $$
 SELECT p.org,p.project FROM execution.projects p JOIN execution.worker_credentials w USING(org,project)
 WHERE p.active AND w.enabled AND w.pool=p_pool AND w.token_hash=p_hash
 ORDER BY p.org,p.project LIMIT 65
$$;
REVOKE ALL ON FUNCTION execution.discover_projects(text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION execution.discover_projects(text,text) TO wion_runtime;
CREATE FUNCTION execution.assign_worker_templates(p_org uuid,p_project uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,execution AS $$
BEGIN
 IF p_org::text IS DISTINCT FROM current_setting('wion.org',true) OR
    p_project::text IS DISTINCT FROM current_setting('wion.project',true) THEN RETURN false; END IF;
 -- Serialize provisioning across organizations; no secrets returned.
 PERFORM pg_advisory_xact_lock(821019);
 IF (SELECT count(*) FROM execution.worker_pool_templates) <> 6 OR EXISTS(
  SELECT 1 FROM execution.worker_pool_templates t WHERE
  (SELECT count(*) FROM execution.worker_credentials w WHERE w.pool=t.pool AND w.token_hash=t.token_hash AND w.enabled)>=64
 ) THEN RETURN false; END IF;
 INSERT INTO execution.worker_credentials(org,project,pool,token_hash)
 SELECT p_org,p_project,pool,token_hash FROM execution.worker_pool_templates;
 RETURN true;
END $$;
REVOKE ALL ON FUNCTION execution.assign_worker_templates(uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION execution.assign_worker_templates(uuid,uuid) TO wion_control;
COMMIT;

-- ============================================================================
-- ENTERPRISE GOVERNANCE
-- ============================================================================
-- Additive v1.9. Apply once as migration owner before upgrading application hosts.
BEGIN;
CREATE TABLE control.project_roles (
 org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL,
 name text NOT NULL CHECK(length(name) BETWEEN 1 AND 128),
 permissions text[] NOT NULL CHECK(cardinality(permissions) BETWEEN 1 AND 4 AND permissions <@ ARRAY['read','edit','publish','operate']::text[]),
 revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
 PRIMARY KEY(org,project,id), FOREIGN KEY(org,project) REFERENCES control.project_directory
);
CREATE TABLE control.role_bindings (
 org uuid NOT NULL, project uuid NOT NULL, subject text NOT NULL CHECK(length(subject) BETWEEN 1 AND 256),
 role_id uuid NOT NULL, PRIMARY KEY(org,project,subject),
 FOREIGN KEY(org,project,role_id) REFERENCES control.project_roles(org,project,id)
);
CREATE TABLE control.service_accounts (
 org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL,
 name text NOT NULL CHECK(length(name) BETWEEN 1 AND 128),
 role_id uuid NOT NULL, token_hash bytea NOT NULL CHECK(octet_length(token_hash)=32),
 revision bigint NOT NULL DEFAULT 1 CHECK(revision>0), enabled boolean NOT NULL DEFAULT true,
 expires_at timestamptz NOT NULL,
 PRIMARY KEY(org,project,id),
 FOREIGN KEY(org,project,role_id) REFERENCES control.project_roles(org,project,id)
);
CREATE TABLE execution.model_registry (
 org uuid NOT NULL, project uuid NOT NULL, model_version uuid NOT NULL, price_version uuid NOT NULL,
 enabled boolean NOT NULL DEFAULT true, revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
 PRIMARY KEY(org,project,model_version),
 FOREIGN KEY(org,project,model_version) REFERENCES execution.published_versions(org,project,version_id),
 FOREIGN KEY(org,project,price_version) REFERENCES execution.published_versions(org,project,version_id)
);
CREATE TABLE execution.provider_credentials (
 org uuid NOT NULL, project uuid NOT NULL, provider text NOT NULL CHECK(provider='openai'),
 revision bigint NOT NULL CHECK(revision>0), enabled boolean NOT NULL, key_id text NOT NULL,
 encrypted bytea, updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
 CHECK((enabled AND encrypted IS NOT NULL AND octet_length(encrypted) BETWEEN 29 AND 4124) OR (NOT enabled AND encrypted IS NULL)),
 PRIMARY KEY(org,project,provider), FOREIGN KEY(org,project) REFERENCES execution.projects
);
DO $$ DECLARE entry text; BEGIN
 FOREACH entry IN ARRAY ARRAY['control.project_roles','control.role_bindings','control.service_accounts','execution.provider_credentials','execution.model_registry'] LOOP
  EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY',entry);
  EXECUTE format('ALTER TABLE %s FORCE ROW LEVEL SECURITY',entry);
  EXECUTE format('CREATE POLICY enterprise_scope ON %s USING (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true)) WITH CHECK (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))',entry);
 END LOOP;
END $$;
GRANT SELECT,INSERT,UPDATE ON control.project_roles,control.service_accounts,execution.provider_credentials,execution.model_registry TO wion_control;
GRANT SELECT,INSERT,UPDATE,DELETE ON control.role_bindings TO wion_control;
GRANT SELECT ON execution.provider_credentials,execution.model_registry TO wion_runtime;
REVOKE UPDATE ON execution.model_registry FROM wion_control;
GRANT UPDATE(enabled,revision) ON execution.model_registry TO wion_control;
CREATE INDEX model_pending_scope ON execution.model_calls(org,project,created_at) WHERE accounting IN ('reserved','pending');
CREATE INDEX outbox_unresolved_scope ON execution.outbox(org,project,created_at) WHERE state IN ('pending','dead');
CREATE INDEX custom_role_subject ON control.role_bindings(subject,org,project);

-- UTC cycle of claim, not settlement. A late reconciliation never moves spend to another month.
CREATE TABLE execution.monthly_budgets (
 org uuid NOT NULL, kind text NOT NULL CHECK(kind IN ('org','project')), account uuid NOT NULL,
 month date NOT NULL CHECK(EXTRACT(day FROM month)=1),
 limit_usd numeric(20,8) CHECK(limit_usd>=0),
 reserved_usd numeric(20,8) NOT NULL DEFAULT 0 CHECK(reserved_usd>=0),
 spent_usd numeric(20,8) NOT NULL DEFAULT 0 CHECK(spent_usd>=0),
 revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
 PRIMARY KEY(org,kind,account,month),
 FOREIGN KEY(org,kind,account) REFERENCES execution.budget_accounts
);
INSERT INTO execution.monthly_budgets(org,kind,account,month,reserved_usd,spent_usd)
SELECT l.org, a.kind, a.account, date_trunc('month',m.created_at AT TIME ZONE 'UTC')::date,
 SUM(l.reserved_delta),SUM(l.spent_delta)
FROM execution.usage_ledger l JOIN execution.model_calls m USING(org,project,run_id,call_id)
CROSS JOIN LATERAL (VALUES ('org',l.org),('project',l.project)) a(kind,account)
GROUP BY l.org,a.kind,a.account,date_trunc('month',m.created_at AT TIME ZONE 'UTC')::date;
ALTER TABLE execution.monthly_budgets ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.monthly_budgets FORCE ROW LEVEL SECURITY;
CREATE POLICY monthly_scope ON execution.monthly_budgets USING
 (org::text=current_setting('wion.org',true) AND (kind='org' AND account=org OR kind='project' AND account::text=current_setting('wion.project',true)))
 WITH CHECK (org::text=current_setting('wion.org',true) AND (kind='org' AND account=org OR kind='project' AND account::text=current_setting('wion.project',true)));
GRANT SELECT ON execution.monthly_budgets TO wion_runtime,wion_control;
GRANT INSERT(org,kind,account,month), UPDATE(reserved_usd,spent_usd) ON execution.monthly_budgets TO wion_runtime;
GRANT INSERT(org,kind,account,month,limit_usd), UPDATE(limit_usd,revision) ON execution.monthly_budgets TO wion_control;
CREATE FUNCTION execution.apply_monthly_usage() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog,execution AS $$
DECLARE cycle date; k text; a uuid;
BEGIN
 SELECT date_trunc('month',created_at AT TIME ZONE 'UTC')::date INTO STRICT cycle
 FROM execution.model_calls WHERE org=NEW.org AND project=NEW.project AND run_id=NEW.run_id AND call_id=NEW.call_id;
 FOREACH k IN ARRAY ARRAY['org','project'] LOOP
  a := CASE WHEN k='org' THEN NEW.org ELSE NEW.project END;
  INSERT INTO execution.monthly_budgets(org,kind,account,month) VALUES(NEW.org,k,a,cycle) ON CONFLICT DO NOTHING;
  UPDATE execution.monthly_budgets SET reserved_usd=reserved_usd+NEW.reserved_delta, spent_usd=spent_usd+NEW.spent_delta
  WHERE org=NEW.org AND kind=k AND account=a AND month=cycle
  AND (NEW.event_type<>'reserve' OR limit_usd IS NULL OR spent_usd+reserved_usd+NEW.reserved_delta<=limit_usd);
  IF NOT FOUND THEN
   RAISE EXCEPTION USING ERRCODE='W1901', MESSAGE='monthly_budget_exceeded';
  END IF;
 END LOOP;
 RETURN NEW;
END $$;
-- AFTER INSERT avoids applying a delta for INSERT ... ON CONFLICT DO NOTHING.
CREATE TRIGGER monthly_usage AFTER INSERT ON execution.usage_ledger FOR EACH ROW EXECUTE FUNCTION execution.apply_monthly_usage();
REVOKE ALL ON FUNCTION execution.apply_monthly_usage() FROM PUBLIC;

-- Static topology; deployment operator changes shard count only after draining all pool replicas.
CREATE TABLE execution.worker_pool_topology (
 pool text PRIMARY KEY CHECK(pool IN ('agent','tool','workflow','operator','dispatch','activity')),
 shard_count integer NOT NULL DEFAULT 1 CHECK(shard_count BETWEEN 1 AND 16)
);
INSERT INTO execution.worker_pool_topology(pool) VALUES('agent'),('tool'),('workflow'),('operator'),('dispatch'),('activity');
CREATE FUNCTION execution.project_shard(p_org uuid,p_project uuid,p_count integer) RETURNS integer
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE SET search_path=pg_catalog AS $$
 SELECT get_byte(decode(md5(p_org::text||':'||p_project::text),'hex'),0) % p_count
$$;
CREATE FUNCTION execution.discover_projects(p_pool text,p_hash text,p_count integer,p_index integer)
RETURNS TABLE(org uuid,project uuid)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,execution AS $$
BEGIN
 IF p_index<0 OR p_index>=p_count OR NOT EXISTS(SELECT 1 FROM execution.worker_pool_topology t WHERE t.pool=p_pool AND t.shard_count=p_count)
 THEN RAISE EXCEPTION USING ERRCODE='W1902',MESSAGE='worker_topology_mismatch'; END IF;
 IF NOT EXISTS(SELECT 1 FROM execution.worker_pool_templates t WHERE t.pool=p_pool AND t.token_hash=p_hash)
 THEN RAISE EXCEPTION USING ERRCODE='W1902',MESSAGE='worker_template_denied'; END IF;
 RETURN QUERY SELECT p.org,p.project FROM execution.projects p JOIN execution.worker_credentials w USING(org,project)
 WHERE p.active AND w.enabled AND w.pool=p_pool AND w.token_hash=p_hash
 AND execution.project_shard(p.org,p.project,p_count)=p_index
 ORDER BY p.org,p.project LIMIT 65;
END $$;
REVOKE ALL ON FUNCTION execution.discover_projects(text,text,integer,integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION execution.discover_projects(text,text,integer,integer) TO wion_runtime;
REVOKE EXECUTE ON FUNCTION execution.discover_projects(text,text) FROM wion_runtime;
CREATE OR REPLACE FUNCTION execution.assign_worker_templates(p_org uuid,p_project uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,execution AS $$
BEGIN
 IF p_org::text IS DISTINCT FROM current_setting('wion.org',true) OR
    p_project::text IS DISTINCT FROM current_setting('wion.project',true) THEN RETURN false; END IF;
 PERFORM pg_advisory_xact_lock(821019);
 IF (SELECT count(*) FROM execution.worker_pool_templates)<>6 OR EXISTS(
 SELECT 1 FROM execution.worker_pool_templates t JOIN execution.worker_pool_topology z USING(pool)
 WHERE (SELECT count(*) FROM execution.worker_credentials w WHERE w.pool=t.pool AND w.token_hash=t.token_hash AND w.enabled
 AND execution.project_shard(w.org,w.project,z.shard_count)=execution.project_shard(p_org,p_project,z.shard_count))>=64
 ) THEN RETURN false; END IF;
 INSERT INTO execution.worker_credentials(org,project,pool,token_hash)
 SELECT p_org,p_project,pool,token_hash FROM execution.worker_pool_templates;
 RETURN true;
END $$;
CREATE FUNCTION control.monthly_project_costs(p_org uuid,p_month date,p_offset integer,p_limit integer)
RETURNS TABLE(project uuid,name text,limit_usd numeric,reserved_usd numeric,spent_usd numeric,revision bigint)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,control,execution AS $$
 SELECT p.project,p.name,b.limit_usd,COALESCE(b.reserved_usd,0),COALESCE(b.spent_usd,0),COALESCE(b.revision,0)
 FROM control.project_directory p LEFT JOIN execution.monthly_budgets b
 ON b.org=p.org AND b.kind='project' AND b.account=p.project AND b.month=p_month
 WHERE p.org=p_org AND p_org::text=current_setting('wion.org',true)
 AND current_setting('wion.project',true)='00000000-0000-0000-0000-000000000000'
 ORDER BY p.project OFFSET greatest(0,p_offset) LIMIT least(100,greatest(1,p_limit))
$$;
REVOKE ALL ON FUNCTION control.monthly_project_costs(uuid,date,integer,integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION control.monthly_project_costs(uuid,date,integer,integer) TO wion_control;
ALTER TABLE execution.runs ADD COLUMN trace_parent text CHECK(length(trace_parent)<=128);
CREATE OR REPLACE FUNCTION control.list_organizations(p_subject text,p_offset integer,p_limit integer)
RETURNS TABLE(org uuid,name text,created_at timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,control AS $$
 SELECT o.org,o.name,o.created_at FROM control.organizations o
 WHERE EXISTS(SELECT 1 FROM control.org_members m WHERE m.org=o.org AND m.subject=p_subject)
 OR EXISTS(SELECT 1 FROM control.project_members m WHERE m.org=o.org AND m.subject=p_subject)
 OR EXISTS(SELECT 1 FROM control.role_bindings b WHERE b.org=o.org AND b.subject=p_subject)
 ORDER BY o.org OFFSET greatest(0,p_offset) LIMIT least(100,greatest(1,p_limit))
$$;
CREATE FUNCTION control.has_custom_membership(p_org uuid,p_project uuid,p_subject text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,control AS $$
 SELECT p_org::text=current_setting('wion.org',true) AND EXISTS(
 SELECT 1 FROM control.role_bindings b WHERE b.org=p_org AND (p_project='00000000-0000-0000-0000-000000000000' OR b.project=p_project) AND b.subject=p_subject)
$$;
REVOKE ALL ON FUNCTION control.has_custom_membership(uuid,uuid,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION control.has_custom_membership(uuid,uuid,text) TO wion_control;
COMMIT;
