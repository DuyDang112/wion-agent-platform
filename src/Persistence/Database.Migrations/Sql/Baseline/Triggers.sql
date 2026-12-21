-- Application triggers. FK enforcement remains in the EF migration.

CREATE TRIGGER immutable_control_audit BEFORE DELETE OR UPDATE ON control.audit FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_definition_key BEFORE DELETE OR UPDATE ON execution.definition_keys FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_deployment BEFORE DELETE OR UPDATE ON execution.deployments FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_http_connection_version BEFORE DELETE OR UPDATE ON execution.http_connection_versions FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_http_operation_version BEFORE DELETE OR UPDATE ON execution.http_operation_versions FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_ledger BEFORE DELETE OR UPDATE ON execution.usage_ledger FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_task_version BEFORE DELETE OR UPDATE ON execution.task_versions FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_tool_reconciliation BEFORE DELETE OR UPDATE ON execution.tool_reconciliation FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER immutable_version BEFORE DELETE OR UPDATE ON execution.published_versions FOR EACH ROW EXECUTE FUNCTION execution.deny_mutation();

CREATE TRIGGER monthly_usage AFTER INSERT ON execution.usage_ledger FOR EACH ROW EXECUTE FUNCTION execution.apply_monthly_usage();

CREATE TRIGGER seed_project_settings AFTER INSERT ON execution.projects FOR EACH ROW EXECUTE FUNCTION execution.seed_project_settings();
