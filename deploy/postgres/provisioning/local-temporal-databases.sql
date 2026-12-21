-- Local Compose uses the cluster administrator to create Temporal's dedicated databases and role.
\set ON_ERROR_STOP on
\getenv temporal_password WION_TEMPORAL_DB_PASSWORD
\getenv platform_database WION_PLATFORM_DATABASE
\connect :platform_database

SELECT length(:'temporal_password') > 0 AS password_present
\gset
\if :password_present
\else
    DO $$ BEGIN RAISE EXCEPTION 'Set the local Temporal database password'; END $$;
\endif

SELECT pg_advisory_lock(2186996423054129162);
DO $$
BEGIN
    IF (SELECT count(*) FROM pg_database WHERE datname IN ('wion_temporal', 'wion_temporal_visibility')) < 2
        AND to_regclass('execution.runs') IS NOT NULL
    THEN
        IF EXISTS (SELECT FROM execution.runs) THEN
            RAISE EXCEPTION 'Use a fresh platform database with fresh Temporal stores, or restore the matching Temporal stores';
        END IF;
    END IF;
END $$;

SELECT format('CREATE ROLE wion_temporal LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD %L',
    :'temporal_password')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'wion_temporal')
\gexec

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_roles WHERE rolname = 'wion_temporal' AND rolcanlogin
            AND NOT (rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolreplication)
    ) OR EXISTS (
        SELECT FROM pg_database WHERE datname IN ('wion_temporal', 'wion_temporal_visibility')
            AND datdba <> 'wion_temporal'::regrole
    ) THEN
        RAISE EXCEPTION 'Temporal database provisioning requires the expected role and ownership';
    END IF;
END $$;

SELECT format('CREATE DATABASE %I OWNER wion_temporal', name)
FROM (VALUES ('wion_temporal'), ('wion_temporal_visibility')) AS required(name)
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = name)
\gexec
REVOKE CONNECT ON DATABASE wion_temporal, wion_temporal_visibility FROM PUBLIC;
SELECT pg_advisory_unlock(2186996423054129162);
