# PostgreSQL schema

Fresh empty database: execute all SQL files in lexical order (001–006), exactly
once, as migration owner with BYPASSRLS and ON_ERROR_STOP. Compose init scripts
only run on a fresh data volume. Runtime/control users must remain non-owner.

- 001: execution foundation, artifacts, run/budget state.
- 002: dynamic runtime and durable tool calls.
- 003: control governance, tenants, projects, project roles/settings.
- 004: catalog and version entitlements.
- 005: organization provider credential ownership, project adapter flags,
  MCP registry, connections, permission and one-time OAuth state.
- 006: persisted MCP refresh credential generations and claims.

Existing **v2.0**: drain workers, stop hosts, backup DB and Temporal plus keys,
then apply 005 followed by 006. Old per-project credentials are
not promoted: the old table is retained for rollback/data retention and runtime
read/control write grants are revoked. Organization admin must re-enter the
credential explicitly. Existing mock access remains enabled; real execution
remains blocked until organization provider configuration exists.

Existing v1.9: apply 004, 005 and 006 in order. Separate identity
database is provisioned independently; do not run OpenIddict tables in the
execution database.
Existing v2.1: drain and stop all v2.1 hosts before applying only
`006-mcp-refresh.sql`. Identity uses a separate database with EF migrations.
[Deployment and examples](../../docs/V2.2.md#deployment-and-examples)

