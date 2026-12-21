# PostgreSQL schema

Fresh empty database: execute all SQL files in lexical order (001–007), exactly
once, as migration owner with BYPASSRLS and ON_ERROR_STOP. Compose init scripts
only run on a fresh data volume. Runtime/control users must remain non-owner.

- 001: execution foundation, artifacts, run/budget state.
- 002: dynamic runtime and durable tool calls.
- 003: control governance, tenants, projects, project roles/settings.
- 004: catalog and version entitlements.
- 005: organization provider credential ownership, project adapter flags,
  MCP registry, connections, permission and one-time OAuth state.
- 006: persisted MCP refresh credential generations and claims.
- 007: scoped HTTP connections, immutable task and operation bindings, and task permissions.

Existing **v2.2**: stop admission, drain active work, and stop Control Plane,
the dispatcher, and each previous execution host. Back up PostgreSQL and Temporal, then apply only
`007-declarative-tasks.sql` as the migration owner. This migration preserves
published definitions, pending budget holds, receipts and outbox commands.
The [v2.3 upgrade and rollback guide](../../docs/V2.3.md#upgrade-and-rollback)
details the readiness checks and when to enable declarative authoring.

Existing **v2.0**: drain workers, stop hosts, backup DB and Temporal plus keys,
then apply 005, 006 and 007 in order. Old per-project credentials are
not promoted: the old table is retained for rollback/data retention and runtime
read/control write grants are revoked. Organization admin must re-enter the
credential explicitly. Existing mock access remains enabled; real execution
remains blocked until organization provider configuration exists.

Existing v1.9: apply 004–007 in order. Separate identity
database is provisioned independently; do not run OpenIddict tables in the
execution database.
Existing v2.1: drain and stop all v2.1 hosts before applying only
`006-mcp-refresh.sql` and then `007-declarative-tasks.sql`. Identity uses a separate database with EF migrations.
[Deployment and examples](../../docs/V2.2.md#deployment-and-examples)

