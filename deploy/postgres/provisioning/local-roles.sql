-- Disposable Compose and integration-test clusters. Run as the cluster administrator.
-- Managed deployments provision these roles with their own credentials.
\set ON_ERROR_STOP on
\getenv runtime_password WION_RUNTIME_PASSWORD
\getenv control_password WION_CONTROL_PASSWORD

SELECT length(:'runtime_password') > 0 AND length(:'control_password') > 0 AS passwords_present
\gset
\if :passwords_present
\else
    DO $$ BEGIN RAISE EXCEPTION 'Set both local platform role passwords'; END $$;
\endif

BEGIN;
SELECT format(
    'CREATE ROLE wion_runtime LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION INHERIT PASSWORD %L',
    :'runtime_password')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'wion_runtime')
\gexec
SELECT format(
    'CREATE ROLE wion_control LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION INHERIT PASSWORD %L',
    :'control_password')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'wion_control')
\gexec
COMMIT;
