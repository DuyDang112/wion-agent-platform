-- Additive v2.3 schema. Apply offline to a v2.2 execution database after draining older hosts.
BEGIN;

ALTER TABLE control.drafts DROP CONSTRAINT drafts_kind_check;
ALTER TABLE control.drafts ADD CONSTRAINT drafts_kind_check CHECK(kind IN ('workflow','agent','task'));
ALTER TABLE execution.tool_calls ADD COLUMN request_fingerprint text
    CHECK(request_fingerprint IS NULL OR request_fingerprint ~ '^[0-9a-f]{64}$');

CREATE TABLE execution.http_connections (
    org uuid NOT NULL, project uuid NOT NULL, id uuid NOT NULL,
    name text NOT NULL CHECK(length(name) BETWEEN 1 AND 64),
    enabled boolean NOT NULL DEFAULT true,
    revision bigint NOT NULL DEFAULT 1 CHECK(revision > 0),
    credential_version uuid,
    credential_revision bigint,
    credential_key text,
    credential_cipher bytea,
    PRIMARY KEY(org,project,id),
    UNIQUE(org,project,name),
    FOREIGN KEY(org,project) REFERENCES execution.projects(org,project),
    CHECK ((credential_version IS NULL AND credential_revision IS NULL AND credential_key IS NULL AND credential_cipher IS NULL)
        OR (credential_version IS NOT NULL AND credential_revision BETWEEN 1 AND revision AND credential_revision IS NOT NULL
            AND credential_key IS NOT NULL AND credential_cipher IS NOT NULL AND octet_length(credential_cipher) BETWEEN 29 AND 4124))
);

CREATE TABLE execution.http_connection_versions (
    org uuid NOT NULL, project uuid NOT NULL, version_id uuid NOT NULL, connection_id uuid NOT NULL,
    version integer NOT NULL CHECK(version > 0),
    digest text NOT NULL CHECK(digest ~ '^[0-9a-f]{64}$'),
    canonical_json text NOT NULL CHECK(octet_length(canonical_json) BETWEEN 1 AND 16384),
    PRIMARY KEY(org,project,version_id),
    UNIQUE(org,project,connection_id,version),
    UNIQUE(org,project,connection_id,version_id),
    FOREIGN KEY(org,project,connection_id) REFERENCES execution.http_connections(org,project,id)
);
ALTER TABLE execution.http_connections ADD FOREIGN KEY(org,project,id,credential_version)
    REFERENCES execution.http_connection_versions(org,project,connection_id,version_id);

CREATE TABLE execution.http_operation_versions (
    org uuid NOT NULL, project uuid NOT NULL, version_id uuid NOT NULL, connection_version uuid NOT NULL,
    name text NOT NULL CHECK(length(name) BETWEEN 1 AND 64),
    version integer NOT NULL CHECK(version > 0),
    digest text NOT NULL CHECK(digest ~ '^[0-9a-f]{64}$'),
    canonical_json text NOT NULL CHECK(octet_length(canonical_json) BETWEEN 1 AND 65536),
    PRIMARY KEY(org,project,version_id),
    UNIQUE(org,project,connection_version,name,version),
    UNIQUE(org,project,connection_version,version_id),
    FOREIGN KEY(org,project,connection_version) REFERENCES execution.http_connection_versions(org,project,version_id)
);

-- The canonical definition remains in published_versions with kind=capability.
CREATE TABLE execution.task_versions (
    org uuid NOT NULL, project uuid NOT NULL, capability_version uuid NOT NULL, task_id uuid NOT NULL,
    draft_revision bigint NOT NULL CHECK(draft_revision > 0),
    kind text NOT NULL CHECK(kind IN ('http','rule','decision','transform','validation')),
    connection_version uuid,
    operation_version uuid,
    PRIMARY KEY(org,project,capability_version),
    FOREIGN KEY(org,project,capability_version) REFERENCES execution.published_versions(org,project,version_id),
    FOREIGN KEY(org,project,task_id) REFERENCES control.drafts(org,project,id),
    FOREIGN KEY(org,project,connection_version,operation_version)
        REFERENCES execution.http_operation_versions(org,project,connection_version,version_id),
    CHECK ((kind='http' AND connection_version IS NOT NULL AND operation_version IS NOT NULL)
        OR (kind<>'http' AND connection_version IS NULL AND operation_version IS NULL))
);
CREATE INDEX task_versions_by_task ON execution.task_versions(org,project,task_id,capability_version);

CREATE TABLE execution.task_permissions (
    org uuid NOT NULL, project uuid NOT NULL, capability_version uuid NOT NULL,
    enabled boolean NOT NULL DEFAULT false, revision bigint NOT NULL DEFAULT 1 CHECK(revision > 0),
    PRIMARY KEY(org,project,capability_version),
    FOREIGN KEY(org,project,capability_version) REFERENCES execution.task_versions(org,project,capability_version)
);

CREATE TRIGGER immutable_http_connection_version BEFORE UPDATE OR DELETE ON execution.http_connection_versions
    FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();
CREATE TRIGGER immutable_http_operation_version BEFORE UPDATE OR DELETE ON execution.http_operation_versions
    FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();
CREATE TRIGGER immutable_task_version BEFORE UPDATE OR DELETE ON execution.task_versions
    FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

DO $$ DECLARE table_name text; BEGIN
    FOREACH table_name IN ARRAY ARRAY['http_connections','http_connection_versions','http_operation_versions','task_versions','task_permissions'] LOOP
        EXECUTE format('ALTER TABLE execution.%I ENABLE ROW LEVEL SECURITY',table_name);
        EXECUTE format('ALTER TABLE execution.%I FORCE ROW LEVEL SECURITY',table_name);
        EXECUTE format('CREATE POLICY project_scope ON execution.%I
            USING (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))
            WITH CHECK (org::text=current_setting(''wion.org'',true) AND project::text=current_setting(''wion.project'',true))',table_name);
    END LOOP;
END $$;

GRANT SELECT ON execution.http_connections,execution.http_connection_versions,execution.http_operation_versions,
    execution.task_versions,execution.task_permissions TO wion_runtime;
GRANT SELECT,INSERT ON execution.http_connections,execution.http_connection_versions,execution.http_operation_versions,
    execution.task_versions,execution.task_permissions TO wion_control;
GRANT UPDATE(enabled,revision,credential_version,credential_revision,credential_key,credential_cipher)
    ON execution.http_connections TO wion_control;
GRANT UPDATE(enabled,revision) ON execution.task_permissions TO wion_control;
COMMIT;
