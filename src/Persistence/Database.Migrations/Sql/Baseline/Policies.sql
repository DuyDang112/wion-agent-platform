-- Preserve policy expressions, forced RLS and the RLS enable flags.

ALTER TABLE ONLY control.audit FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.bootstrap_receipts FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.drafts FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.org_members FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.organizations FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.project_directory FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.project_members FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.project_roles FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.role_bindings FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY control.service_accounts FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.activity_leases FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.agent_conversations FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.approval_requests FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.artifacts FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.budget_accounts FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.definition_keys FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.deployment_access FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.deployments FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.http_connection_versions FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.http_connections FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.http_operation_versions FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.knowledge_access FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.mcp_connections FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.mcp_oauth_states FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.mcp_servers FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.mcp_tools FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.model_calls FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.monthly_budgets FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.organization_model_access FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.organization_model_providers FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.outbox FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.project_model_access FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.project_settings FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.projects FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.provider_credentials FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.published_versions FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.run_conversations FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.runs FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.step_executions FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.task_permissions FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.task_versions FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.tool_calls FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.tool_permissions FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.tool_reconciliation FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.usage_ledger FORCE ROW LEVEL SECURITY;

ALTER TABLE ONLY execution.worker_credentials FORCE ROW LEVEL SECURITY;

ALTER TABLE control.audit ENABLE ROW LEVEL SECURITY;

ALTER TABLE control.bootstrap_receipts ENABLE ROW LEVEL SECURITY;

CREATE POLICY directory_scope ON control.bootstrap_receipts USING (((org)::text = current_setting('wion.org'::text, true))) WITH CHECK (((org)::text = current_setting('wion.org'::text, true)));

CREATE POLICY directory_scope ON control.org_members USING (((org)::text = current_setting('wion.org'::text, true))) WITH CHECK (((org)::text = current_setting('wion.org'::text, true)));

CREATE POLICY directory_scope ON control.organizations USING (((org)::text = current_setting('wion.org'::text, true))) WITH CHECK (((org)::text = current_setting('wion.org'::text, true)));

CREATE POLICY directory_scope ON control.project_directory USING (((org)::text = current_setting('wion.org'::text, true))) WITH CHECK (((org)::text = current_setting('wion.org'::text, true)));

CREATE POLICY directory_scope ON control.project_members USING (((org)::text = current_setting('wion.org'::text, true))) WITH CHECK (((org)::text = current_setting('wion.org'::text, true)));

ALTER TABLE control.drafts ENABLE ROW LEVEL SECURITY;

CREATE POLICY enterprise_scope ON control.project_roles USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY enterprise_scope ON control.role_bindings USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY enterprise_scope ON control.service_accounts USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

ALTER TABLE control.org_members ENABLE ROW LEVEL SECURITY;

ALTER TABLE control.organizations ENABLE ROW LEVEL SECURITY;

ALTER TABLE control.project_directory ENABLE ROW LEVEL SECURITY;

ALTER TABLE control.project_members ENABLE ROW LEVEL SECURITY;

ALTER TABLE control.project_roles ENABLE ROW LEVEL SECURITY;

ALTER TABLE control.role_bindings ENABLE ROW LEVEL SECURITY;

ALTER TABLE control.service_accounts ENABLE ROW LEVEL SECURITY;

CREATE POLICY tenant_scope ON control.audit USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON control.drafts USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

ALTER TABLE execution.activity_leases ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.agent_conversations ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.approval_requests ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.artifacts ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.budget_accounts ENABLE ROW LEVEL SECURITY;

CREATE POLICY budget_scope ON execution.budget_accounts USING ((((org)::text = current_setting('wion.org'::text, true)) AND (((kind = 'org'::text) AND (account = org)) OR ((kind = 'project'::text) AND ((account)::text = current_setting('wion.project'::text, true)))))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND (((kind = 'org'::text) AND (account = org)) OR ((kind = 'project'::text) AND ((account)::text = current_setting('wion.project'::text, true))))));

ALTER TABLE execution.definition_keys ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.deployment_access ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.deployments ENABLE ROW LEVEL SECURITY;

CREATE POLICY enterprise_scope ON execution.project_model_access USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY enterprise_scope ON execution.provider_credentials USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

ALTER TABLE execution.http_connection_versions ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.http_connections ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.http_operation_versions ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.knowledge_access ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.mcp_connections ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.mcp_oauth_states ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.mcp_servers ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.mcp_tools ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.model_calls ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.monthly_budgets ENABLE ROW LEVEL SECURITY;

CREATE POLICY monthly_scope ON execution.monthly_budgets USING ((((org)::text = current_setting('wion.org'::text, true)) AND (((kind = 'org'::text) AND (account = org)) OR ((kind = 'project'::text) AND ((account)::text = current_setting('wion.project'::text, true)))))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND (((kind = 'org'::text) AND (account = org)) OR ((kind = 'project'::text) AND ((account)::text = current_setting('wion.project'::text, true))))));

CREATE POLICY org_provider_scope ON execution.organization_model_providers USING (((org)::text = current_setting('wion.org'::text, true))) WITH CHECK (((org)::text = current_setting('wion.org'::text, true)));

ALTER TABLE execution.organization_model_access ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.organization_model_providers ENABLE ROW LEVEL SECURITY;

CREATE POLICY organization_model_scope ON execution.organization_model_access USING (((org)::text = current_setting('wion.org'::text, true))) WITH CHECK (((org)::text = current_setting('wion.org'::text, true)));

ALTER TABLE execution.outbox ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.project_model_access ENABLE ROW LEVEL SECURITY;

CREATE POLICY project_scope ON execution.http_connection_versions USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.http_connections USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.http_operation_versions USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.mcp_connections USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.mcp_oauth_states USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.mcp_servers USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.mcp_tools USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.task_permissions USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.task_versions USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY project_scope ON execution.tool_permissions USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

ALTER TABLE execution.project_settings ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.projects ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.provider_credentials ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.published_versions ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.run_conversations ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.runs ENABLE ROW LEVEL SECURITY;

CREATE POLICY settings_scope ON execution.project_settings USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

ALTER TABLE execution.step_executions ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.task_permissions ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.task_versions ENABLE ROW LEVEL SECURITY;

CREATE POLICY tenant_scope ON execution.activity_leases USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.agent_conversations USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.approval_requests USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.artifacts USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.definition_keys USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.deployment_access USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.deployments USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.knowledge_access USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.model_calls USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.outbox USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.projects USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.published_versions USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.run_conversations USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.runs USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.step_executions USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.tool_calls USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.tool_reconciliation USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.usage_ledger USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

CREATE POLICY tenant_scope ON execution.worker_credentials USING ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true)))) WITH CHECK ((((org)::text = current_setting('wion.org'::text, true)) AND ((project)::text = current_setting('wion.project'::text, true))));

ALTER TABLE execution.tool_calls ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.tool_permissions ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.tool_reconciliation ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.usage_ledger ENABLE ROW LEVEL SECURITY;

ALTER TABLE execution.worker_credentials ENABLE ROW LEVEL SECURITY;
