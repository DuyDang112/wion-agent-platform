-- Activate the agent/task topology after old admissions and pollers have stopped.
BEGIN;

DO $$
BEGIN
 IF EXISTS(SELECT 1 FROM execution.runs WHERE status IN ('accepted','running','cancel_requested'))
 THEN RAISE EXCEPTION 'Drain active runs before changing execution worker pools'; END IF;
END $$;

DELETE FROM execution.worker_credentials WHERE pool IN ('workflow','activity','tool');
DELETE FROM execution.worker_pool_templates WHERE pool IN ('workflow','activity','tool');
DELETE FROM execution.worker_pool_topology WHERE pool IN ('workflow','activity','tool');

ALTER TABLE execution.worker_credentials DROP CONSTRAINT worker_credentials_pool_check;
ALTER TABLE execution.worker_credentials ADD CONSTRAINT worker_credentials_pool_check
 CHECK(pool IN ('agent','task','operator','dispatch'));
ALTER TABLE execution.worker_pool_templates DROP CONSTRAINT worker_pool_templates_pool_check;
ALTER TABLE execution.worker_pool_templates ADD CONSTRAINT worker_pool_templates_pool_check
 CHECK(pool IN ('agent','task','operator','dispatch'));
ALTER TABLE execution.worker_pool_topology DROP CONSTRAINT worker_pool_topology_pool_check;
ALTER TABLE execution.worker_pool_topology ADD CONSTRAINT worker_pool_topology_pool_check
 CHECK(pool IN ('agent','task','operator','dispatch'));
INSERT INTO execution.worker_pool_topology(pool) VALUES('task');

CREATE OR REPLACE FUNCTION execution.assign_worker_templates(p_org uuid,p_project uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,execution AS $$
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

COMMIT;
