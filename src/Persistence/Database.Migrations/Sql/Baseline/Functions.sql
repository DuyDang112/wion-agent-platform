-- Final PostgreSQL function definitions from the 001–008 reference.

CREATE FUNCTION control.has_custom_membership(p_org uuid, p_project uuid, p_subject text) RETURNS boolean
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'pg_catalog', 'control'
    AS $$
 SELECT p_org::text=current_setting('wion.org',true) AND EXISTS(
 SELECT 1 FROM control.role_bindings b WHERE b.org=p_org AND (p_project='00000000-0000-0000-0000-000000000000' OR b.project=p_project) AND b.subject=p_subject)
$$;

CREATE FUNCTION control.list_organizations(p_subject text, p_offset integer, p_limit integer) RETURNS TABLE(org uuid, name text, created_at timestamp with time zone)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'pg_catalog', 'control'
    AS $$
 SELECT o.org,o.name,o.created_at FROM control.organizations o
 WHERE EXISTS(SELECT 1 FROM control.org_members m WHERE m.org=o.org AND m.subject=p_subject)
 OR EXISTS(SELECT 1 FROM control.project_members m WHERE m.org=o.org AND m.subject=p_subject)
 OR EXISTS(SELECT 1 FROM control.role_bindings b WHERE b.org=o.org AND b.subject=p_subject)
 ORDER BY o.org OFFSET greatest(0,p_offset) LIMIT least(100,greatest(1,p_limit))
$$;

CREATE FUNCTION control.monthly_project_costs(p_org uuid, p_month date, p_offset integer, p_limit integer) RETURNS TABLE(project uuid, name text, limit_usd numeric, reserved_usd numeric, spent_usd numeric, revision bigint)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'pg_catalog', 'control', 'execution'
    AS $$
 SELECT p.project,p.name,b.limit_usd,COALESCE(b.reserved_usd,0),COALESCE(b.spent_usd,0),COALESCE(b.revision,0)
 FROM control.project_directory p LEFT JOIN execution.monthly_budgets b
 ON b.org=p.org AND b.kind='project' AND b.account=p.project AND b.month=p_month
 WHERE p.org=p_org AND p_org::text=current_setting('wion.org',true)
 AND current_setting('wion.project',true)='00000000-0000-0000-0000-000000000000'
 ORDER BY p.project OFFSET greatest(0,p_offset) LIMIT least(100,greatest(1,p_limit))
$$;

CREATE FUNCTION execution.apply_monthly_usage() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path TO 'pg_catalog', 'execution'
    AS $$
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

CREATE FUNCTION execution.assign_worker_templates(p_org uuid, p_project uuid) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'pg_catalog', 'execution'
    AS $$
BEGIN
 IF p_org::text IS DISTINCT FROM current_setting('wion.org',true) OR
    p_project::text IS DISTINCT FROM current_setting('wion.project',true) THEN RETURN false; END IF;
 PERFORM pg_advisory_xact_lock(821019);
 IF (SELECT count(*) FROM execution.worker_pool_templates)<>4 OR EXISTS(
 SELECT 1 FROM execution.worker_pool_templates t JOIN execution.worker_pool_topology z USING(pool)
 WHERE (SELECT count(*) FROM execution.worker_credentials w WHERE w.pool=t.pool AND w.token_hash=t.token_hash AND w.enabled
 AND execution.project_shard(w.org,w.project,z.shard_count)=execution.project_shard(p_org,p_project,z.shard_count))>=64
 ) THEN RETURN false; END IF;
 INSERT INTO execution.worker_credentials(org,project,pool,token_hash)
 SELECT p_org,p_project,pool,token_hash FROM execution.worker_pool_templates;
 RETURN true;
END $$;

CREATE FUNCTION execution.deny_mutation() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN RAISE EXCEPTION 'immutable execution record'; END $$;

CREATE FUNCTION execution.discover_projects(p_pool text, p_hash text) RETURNS TABLE(org uuid, project uuid)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'pg_catalog', 'execution'
    AS $$
 SELECT p.org,p.project FROM execution.projects p JOIN execution.worker_credentials w USING(org,project)
 WHERE p.active AND w.enabled AND w.pool=p_pool AND w.token_hash=p_hash
 ORDER BY p.org,p.project LIMIT 65
$$;

CREATE FUNCTION execution.discover_projects(p_pool text, p_hash text, p_count integer, p_index integer) RETURNS TABLE(org uuid, project uuid)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'pg_catalog', 'execution'
    AS $$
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

CREATE FUNCTION execution.project_shard(p_org uuid, p_project uuid, p_count integer) RETURNS integer
    LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
    SET search_path TO 'pg_catalog'
    AS $$
 SELECT get_byte(decode(md5(p_org::text||':'||p_project::text),'hex'),0) % p_count
$$;

CREATE FUNCTION execution.seed_project_settings() RETURNS trigger
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'pg_catalog', 'execution'
    AS $$
BEGIN
 INSERT INTO execution.project_settings(org,project) VALUES(NEW.org,NEW.project);
 RETURN NEW;
END $$;



SET default_tablespace = '';

SET default_table_access_method = heap;
