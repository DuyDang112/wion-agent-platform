-- Preserve table, column, schema and function ACLs for the provisioned roles.

GRANT USAGE ON SCHEMA control TO wion_control;

GRANT USAGE ON SCHEMA execution TO wion_runtime;
GRANT USAGE ON SCHEMA execution TO wion_control;

REVOKE ALL ON FUNCTION control.has_custom_membership(p_org uuid, p_project uuid, p_subject text) FROM PUBLIC;
GRANT ALL ON FUNCTION control.has_custom_membership(p_org uuid, p_project uuid, p_subject text) TO wion_control;

REVOKE ALL ON FUNCTION control.list_organizations(p_subject text, p_offset integer, p_limit integer) FROM PUBLIC;
GRANT ALL ON FUNCTION control.list_organizations(p_subject text, p_offset integer, p_limit integer) TO wion_control;

REVOKE ALL ON FUNCTION control.monthly_project_costs(p_org uuid, p_month date, p_offset integer, p_limit integer) FROM PUBLIC;
GRANT ALL ON FUNCTION control.monthly_project_costs(p_org uuid, p_month date, p_offset integer, p_limit integer) TO wion_control;

REVOKE ALL ON FUNCTION execution.apply_monthly_usage() FROM PUBLIC;

REVOKE ALL ON FUNCTION execution.assign_worker_templates(p_org uuid, p_project uuid) FROM PUBLIC;
GRANT ALL ON FUNCTION execution.assign_worker_templates(p_org uuid, p_project uuid) TO wion_control;

REVOKE ALL ON FUNCTION execution.discover_projects(p_pool text, p_hash text) FROM PUBLIC;

REVOKE ALL ON FUNCTION execution.discover_projects(p_pool text, p_hash text, p_count integer, p_index integer) FROM PUBLIC;
GRANT ALL ON FUNCTION execution.discover_projects(p_pool text, p_hash text, p_count integer, p_index integer) TO wion_runtime;

REVOKE ALL ON FUNCTION execution.seed_project_settings() FROM PUBLIC;

GRANT SELECT,INSERT ON TABLE control.audit TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE control.drafts TO wion_control;

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE control.org_members TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE control.organizations TO wion_control;

GRANT SELECT,INSERT ON TABLE control.platform_model_audit TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE control.project_directory TO wion_control;

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE control.project_members TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE control.project_roles TO wion_control;

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE control.role_bindings TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE control.service_accounts TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.activity_leases TO wion_runtime;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.agent_conversations TO wion_runtime;
GRANT SELECT ON TABLE execution.agent_conversations TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.approval_requests TO wion_runtime;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.artifacts TO wion_runtime;

GRANT SELECT ON TABLE execution.budget_accounts TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.budget_accounts TO wion_control;

GRANT UPDATE(limit_usd) ON TABLE execution.budget_accounts TO wion_control;

GRANT UPDATE(reserved_usd) ON TABLE execution.budget_accounts TO wion_runtime;

GRANT UPDATE(spent_usd) ON TABLE execution.budget_accounts TO wion_runtime;

GRANT UPDATE(blocked) ON TABLE execution.budget_accounts TO wion_runtime;

GRANT SELECT ON TABLE execution.definition_keys TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.definition_keys TO wion_control;

GRANT SELECT ON TABLE execution.deployment_access TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.deployment_access TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.deployment_access TO wion_control;

GRANT SELECT ON TABLE execution.deployments TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.deployments TO wion_control;

GRANT SELECT ON TABLE execution.http_connection_versions TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.http_connection_versions TO wion_control;

GRANT SELECT ON TABLE execution.http_connections TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.http_connections TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.http_connections TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.http_connections TO wion_control;

GRANT UPDATE(credential_version) ON TABLE execution.http_connections TO wion_control;

GRANT UPDATE(credential_revision) ON TABLE execution.http_connections TO wion_control;

GRANT UPDATE(credential_key) ON TABLE execution.http_connections TO wion_control;

GRANT UPDATE(credential_cipher) ON TABLE execution.http_connections TO wion_control;

GRANT SELECT ON TABLE execution.http_operation_versions TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.http_operation_versions TO wion_control;

GRANT SELECT ON TABLE execution.knowledge_access TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.knowledge_access TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.knowledge_access TO wion_control;

GRANT SELECT ON TABLE execution.mcp_connections TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.mcp_connections TO wion_control;

GRANT UPDATE(key_id) ON TABLE execution.mcp_connections TO wion_control;

GRANT UPDATE(encrypted) ON TABLE execution.mcp_connections TO wion_control;
GRANT UPDATE(encrypted) ON TABLE execution.mcp_connections TO wion_runtime;

GRANT UPDATE(expires_at) ON TABLE execution.mcp_connections TO wion_control;
GRANT UPDATE(expires_at) ON TABLE execution.mcp_connections TO wion_runtime;

GRANT UPDATE(enabled) ON TABLE execution.mcp_connections TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.mcp_connections TO wion_control;

GRANT UPDATE(oauth_refresh) ON TABLE execution.mcp_connections TO wion_control;
GRANT UPDATE(oauth_refresh) ON TABLE execution.mcp_connections TO wion_runtime;

GRANT UPDATE(refresh_generation) ON TABLE execution.mcp_connections TO wion_control;
GRANT UPDATE(refresh_generation) ON TABLE execution.mcp_connections TO wion_runtime;

GRANT UPDATE(refresh_claimed) ON TABLE execution.mcp_connections TO wion_control;
GRANT UPDATE(refresh_claimed) ON TABLE execution.mcp_connections TO wion_runtime;

GRANT SELECT,INSERT,DELETE ON TABLE execution.mcp_oauth_states TO wion_control;

GRANT SELECT ON TABLE execution.mcp_servers TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.mcp_servers TO wion_control;

GRANT SELECT ON TABLE execution.mcp_tools TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.mcp_tools TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.model_calls TO wion_runtime;

GRANT SELECT ON TABLE execution.monthly_budgets TO wion_runtime;
GRANT SELECT ON TABLE execution.monthly_budgets TO wion_control;

GRANT INSERT(org) ON TABLE execution.monthly_budgets TO wion_runtime;
GRANT INSERT(org) ON TABLE execution.monthly_budgets TO wion_control;

GRANT INSERT(kind) ON TABLE execution.monthly_budgets TO wion_runtime;
GRANT INSERT(kind) ON TABLE execution.monthly_budgets TO wion_control;

GRANT INSERT(account) ON TABLE execution.monthly_budgets TO wion_runtime;
GRANT INSERT(account) ON TABLE execution.monthly_budgets TO wion_control;

GRANT INSERT(month) ON TABLE execution.monthly_budgets TO wion_runtime;
GRANT INSERT(month) ON TABLE execution.monthly_budgets TO wion_control;

GRANT INSERT(limit_usd),UPDATE(limit_usd) ON TABLE execution.monthly_budgets TO wion_control;

GRANT UPDATE(reserved_usd) ON TABLE execution.monthly_budgets TO wion_runtime;

GRANT UPDATE(spent_usd) ON TABLE execution.monthly_budgets TO wion_runtime;

GRANT UPDATE(revision) ON TABLE execution.monthly_budgets TO wion_control;

GRANT SELECT ON TABLE execution.organization_model_access TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.organization_model_access TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.organization_model_access TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.organization_model_access TO wion_control;

GRANT SELECT ON TABLE execution.organization_model_providers TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.organization_model_providers TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.organization_model_providers TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.organization_model_providers TO wion_control;

GRANT UPDATE(key_id) ON TABLE execution.organization_model_providers TO wion_control;

GRANT UPDATE(encrypted) ON TABLE execution.organization_model_providers TO wion_control;

GRANT UPDATE(updated_at) ON TABLE execution.organization_model_providers TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.outbox TO wion_runtime;

GRANT SELECT ON TABLE execution.platform_model_catalog TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.platform_model_catalog TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.platform_model_catalog TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.platform_model_catalog TO wion_control;

GRANT SELECT,INSERT ON TABLE execution.project_model_access TO wion_control;
GRANT SELECT ON TABLE execution.project_model_access TO wion_runtime;

GRANT UPDATE(enabled) ON TABLE execution.project_model_access TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.project_model_access TO wion_control;

GRANT SELECT,UPDATE ON TABLE execution.project_settings TO wion_control;
GRANT SELECT ON TABLE execution.project_settings TO wion_runtime;

GRANT SELECT ON TABLE execution.projects TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.projects TO wion_control;

GRANT SELECT ON TABLE execution.provider_credentials TO wion_control;

GRANT SELECT ON TABLE execution.published_versions TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.published_versions TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.run_conversations TO wion_runtime;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.runs TO wion_runtime;
GRANT SELECT ON TABLE execution.runs TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.step_executions TO wion_runtime;

GRANT SELECT ON TABLE execution.task_permissions TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.task_permissions TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.task_permissions TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.task_permissions TO wion_control;

GRANT SELECT ON TABLE execution.task_versions TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.task_versions TO wion_control;

GRANT SELECT,INSERT,UPDATE ON TABLE execution.tool_calls TO wion_runtime;

GRANT SELECT ON TABLE execution.tool_permissions TO wion_runtime;
GRANT SELECT,INSERT ON TABLE execution.tool_permissions TO wion_control;

GRANT UPDATE(enabled) ON TABLE execution.tool_permissions TO wion_control;

GRANT UPDATE(revision) ON TABLE execution.tool_permissions TO wion_control;

GRANT SELECT,INSERT ON TABLE execution.tool_reconciliation TO wion_runtime;

GRANT SELECT,INSERT ON TABLE execution.usage_ledger TO wion_runtime;
GRANT SELECT ON TABLE execution.usage_ledger TO wion_control;

GRANT SELECT ON TABLE execution.worker_credentials TO wion_runtime;
