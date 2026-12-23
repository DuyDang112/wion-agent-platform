# Platform provisioning

This deployment job runs after Database.Migrations and exits before API and
worker startup. Root, Control-only and Execution-only Compose include the
same job. It provisions the initial tenant, budgets, worker credentials and
immutable provider profiles using the existing publication writers.

Use `WION_ADMIN_CONNECTION` only in the deployment job. Supply the target
organization/project, the four worker credentials, and the administrator
subject or local membership mode through deployment configuration. Existing
`WION_BOOTSTRAP_*` settings apply to the provisioning job. Reruns preserve
revoked memberships, credential revisions and immutable profiles.

[Local configuration](compose.yaml) · [Platform database runbook](../postgres/README.md)
