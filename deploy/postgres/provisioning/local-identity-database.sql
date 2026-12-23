-- Local Compose provisions Identity's database and roles before the Identity migration.
\set ON_ERROR_STOP on
\getenv identity_password WION_IDENTITY_DB_PASSWORD
\getenv runtime_password WION_IDENTITY_RUNTIME_DB_PASSWORD

SELECT length(:'identity_password') > 0 AND length(:'runtime_password') > 0
    AND :'identity_password' <> :'runtime_password' AS passwords_valid
\gset
\if :passwords_valid
\else
    DO $$ BEGIN RAISE EXCEPTION 'Identity owner and runtime require distinct passwords'; END $$;
\endif

SELECT pg_advisory_lock(2186996423054129163);
SELECT format(
    'CREATE ROLE %I LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD %L',
    required.role_name, required.password)
FROM (VALUES ('wion_identity', :'identity_password'), ('wion_identity_runtime', :'runtime_password')) AS required(role_name, password)
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = required.role_name)
\gexec

DO $$
BEGIN
    IF EXISTS (
        SELECT FROM pg_roles
        WHERE rolname IN ('wion_identity', 'wion_identity_runtime')
            AND (NOT rolcanlogin OR rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolreplication
                 OR EXISTS (SELECT FROM pg_auth_members WHERE pg_roles.oid IN (roleid, member)))
    ) OR EXISTS (
        SELECT FROM pg_database WHERE datname = 'wion_identity' AND datdba <> 'wion_identity'::regrole
    ) THEN
        RAISE EXCEPTION 'Identity database provisioning requires the dedicated role and ownership';
    END IF;
END $$;

SELECT 'CREATE DATABASE wion_identity OWNER wion_identity'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'wion_identity')
\gexec
REVOKE ALL ON DATABASE wion_identity FROM PUBLIC;
GRANT CONNECT ON DATABASE wion_identity TO wion_identity_runtime;
SELECT pg_advisory_unlock(2186996423054129163);
