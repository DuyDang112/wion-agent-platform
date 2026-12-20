-- Run as migration owner in a disposable populated database after 006.
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['organization_model_providers','mcp_servers','mcp_connections','mcp_tools','tool_permissions'] LOOP
        IF NOT has_table_privilege('wion_runtime','execution.'||t,'SELECT')
            OR has_table_privilege('wion_runtime','execution.'||t,'INSERT')
            OR has_table_privilege('wion_runtime','execution.'||t,'UPDATE')
            OR (t<>'mcp_connections' AND has_any_column_privilege('wion_runtime','execution.'||t,'UPDATE')) THEN
            RAISE EXCEPTION 'Runtime grant violation: %',t;
        END IF;
        IF NOT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON c.relnamespace=n.oid
                      WHERE n.nspname='execution' AND c.relname=t AND c.relrowsecurity AND c.relforcerowsecurity) THEN
            RAISE EXCEPTION 'Forced RLS missing: %',t;
        END IF;
    END LOOP;
    FOR t IN SELECT column_name FROM information_schema.columns
             WHERE table_schema='execution' AND table_name='mcp_connections' LOOP
        IF has_column_privilege('wion_runtime','execution.mcp_connections',t,'UPDATE') <>
           (t IN ('encrypted','expires_at','oauth_refresh','refresh_generation','refresh_claimed')) THEN
            RAISE EXCEPTION 'Runtime MCP refresh grant violation: %',t;
        END IF;
    END LOOP;
    IF has_table_privilege('wion_runtime','execution.provider_credentials','SELECT')
       OR has_table_privilege('wion_control','execution.provider_credentials','INSERT')
       OR has_any_column_privilege('wion_control','execution.provider_credentials','UPDATE')
       OR has_table_privilege('wion_runtime','execution.mcp_oauth_states','SELECT')
       OR has_any_column_privilege('wion_control','execution.mcp_servers','UPDATE')
       OR has_any_column_privilege('wion_control','execution.mcp_tools','UPDATE') THEN
        RAISE EXCEPTION 'Unsafe credential or immutable MCP grants';
    END IF;
END $$;

BEGIN;
SET LOCAL ROLE wion_runtime;
SELECT set_config('wion.org','10000000-0000-4000-8000-000000000001',true),
       set_config('wion.project','10000000-0000-4000-8000-000000000002',true);
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM execution.organization_model_providers WHERE provider='mock' AND enabled) THEN
        RAISE EXCEPTION 'Mock provider migration broken';
    END IF;
END $$;
SELECT set_config('wion.org','ffffffff-ffff-4fff-8fff-ffffffffffff',true);
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM execution.organization_model_providers)
       OR EXISTS (SELECT 1 FROM execution.mcp_connections)
       OR EXISTS (SELECT 1 FROM execution.mcp_tools)
       OR EXISTS (SELECT 1 FROM execution.tool_permissions) THEN
        RAISE EXCEPTION 'Cross-organization registry visibility';
    END IF;
END $$;
ROLLBACK;
