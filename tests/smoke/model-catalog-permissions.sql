-- Disposable v2.0 PostgreSQL only, after populated upgrade. Executed by smoke owner.
-- Check actual grants (including column permissions) and session-scoped RLS.
DO $$
BEGIN
    IF NOT has_table_privilege('wion_runtime','execution.platform_model_catalog','SELECT')
       OR has_table_privilege('wion_runtime','execution.platform_model_catalog','INSERT')
       OR has_column_privilege('wion_runtime','execution.platform_model_catalog','enabled','UPDATE')
       OR has_column_privilege('wion_runtime','execution.organization_model_access','enabled','UPDATE')
       OR has_column_privilege('wion_runtime','execution.project_model_access','enabled','UPDATE')
       OR has_column_privilege('wion_control','execution.platform_model_catalog','model_json','UPDATE')
       OR has_column_privilege('wion_control','execution.platform_model_catalog','price_json','UPDATE')
       OR NOT has_column_privilege('wion_control','execution.platform_model_catalog','enabled','UPDATE')
       OR has_table_privilege('wion_control','control.platform_model_audit','DELETE')
       OR has_table_privilege('wion_control','control.platform_model_audit','UPDATE')
    THEN
        RAISE EXCEPTION 'Unsafe catalog role privileges';
    END IF;
END $$;

BEGIN;
SET LOCAL ROLE wion_runtime;
SELECT set_config('wion.org','10000000-0000-4000-8000-000000000001',true),
       set_config('wion.project','10000000-0000-4000-8000-000000000002',true);
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM execution.project_model_access)
       OR NOT EXISTS (SELECT 1 FROM execution.organization_model_access)
    THEN RAISE EXCEPTION 'Expected scoped entitlements'; END IF;
END $$;

-- Wrong project cannot see private project grants, even under same org.
SELECT set_config('wion.project','ffffffff-ffff-4fff-8fff-ffffffffffff',true);
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM execution.project_model_access)
    THEN RAISE EXCEPTION 'Project RLS leak'; END IF;
END $$;

-- Wrong org cannot see any organization/project grant.
SELECT set_config('wion.org','ffffffff-ffff-4fff-8fff-ffffffffffff',true);
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM execution.organization_model_access)
       OR EXISTS (SELECT 1 FROM execution.project_model_access)
    THEN RAISE EXCEPTION 'Organization RLS leak'; END IF;
END $$;
ROLLBACK;
