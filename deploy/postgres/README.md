# Platform PostgreSQL deployment

[Database.Migrations](../../src/Persistence/Database.Migrations) owns the
Control and Execution schemas and `public."__EFMigrationsHistory"`. The
[shared persistence project](../../src/Persistence/Persistence.PostgreSql)
provides canonical relational mappings and scoped connections. Identity
retains its own database and EF migrations. Temporal storage follows its own
deployment lifecycle.

The current platform hosts accept history
`20261221081947_InitialPlatformBaseline` with EF product version `10.0.16`.
The migrator checks PostgreSQL 17, the catalog contract, application role
privileges and relevant database settings. The reference uses UTF8 with
`en_US.utf8` collation and character classification. Runtime and Control
roles have SELECT on platform history. API, worker and bootstrap startup
require the supported version, and readiness checks it through the workload
roles.

| Database state | Deployment action |
| --- | --- |
| Empty dedicated platform database with the provisioned roles | Run `migrate`. |
| Exact legacy 001–008 schema with no EF history | Run legacy `verify`, then explicit `adopt-baseline`. |
| Supported EF history and matching catalog | Run `migrate` again to verify the current chain. |
| Earlier legacy release | Use the supported offline upgrade for that release and verify the final 001–008 contract before adoption. |
| Partial or unexpected catalog, grants, seeds or history | Stop deployment and compare the restored database with the release contract. |

## Fresh local installation

```sh
docker compose up -d --build --wait
```

Compose waits for PostgreSQL connectivity, provisions the two local roles,
runs the migration job, and then runs deployment bootstrap. The
[Execution-only overlay](../../compose.execution.yaml) uses the same database,
Temporal, migrator and bootstrap with Execution Plane services.

```sh
docker compose -f compose.yaml -f compose.execution.yaml up -d --build --wait
```

For managed deployments, provision `wion_control` and `wion_runtime` as separate
login roles without application-schema ownership, role-management privileges
or RLS bypass. The deployment connection is a dedicated owner with BYPASSRLS
for existing SECURITY DEFINER and forced-RLS requirements. PostgreSQL superuser
privileges are unnecessary. Supply credentials from deployment secrets.
[Local provisioning](provisioning/local-roles.sql) is for disposable
clusters. A [Kubernetes Job template](../kubernetes/database-migrations.example.yaml)
shows the migration secret and workload boundary.

## Adopting a retained database

1. Confirm the prior release and the database, Temporal and key identities.
   Freeze new admissions, drain work as required by the existing execution
   release, and stop bootstrap, API, dispatcher and workers. Preserve
   outstanding receipts and reserved usage for reconciliation.
2. Take and rehearse a coordinated backup of PostgreSQL, Temporal state and
   key material. Run contract verification on the restored copy and record
   its publication, encrypted data, receipt and ledger counts and digests.
   The [fixture digest query](../../docs/validation-persistence/populated-digests.sql)
   is suitable for a small disposable copy.
3. Verify the actual offline database and explicitly adopt it. In local
   Compose, retain the existing project name and volumes.

   ```sh
   docker compose run --rm database-migrations verify --database wionagent --expected legacy-001-008
   docker compose run --rm database-migrations adopt-baseline --database wionagent --expected legacy-001-008 --confirm
   docker compose run --rm database-migrations verify --database wionagent --expected managed
   ```

   The same arguments work with the standalone migrator and
   `WION_MIGRATION_CONNECTION` supplied by the deployment secret. Adoption
   compares the catalog and immutable publication digests under an exclusive
   transaction lock. It adds only the provider-shaped EF history and its
   read grants. Compare the same data digests and ensure the application
   roles still lack history write privileges.
4. Start compatible services and verify readiness. Use read-only canaries,
   then reconcile uncertain external outcomes before resuming admissions.

For a retained 001–007 store, follow the
[unified task cutover](../../docs/V2.3.md#cutover-to-the-unified-task-route)
out of service before attempting adoption. Historical 008 requires terminal
runs, replaces the old worker assignments and retains publication, receipts,
ledger and outbox state. Bootstrap may then provision the intended Task Worker
template and bootstrap project. Provision other approved project grants
explicitly.

Recover a failed pre-commit operation by checking state and retrying the approved
deployment step after resolving the blocker. After reopening, prefer a reviewed
forward correction and reconcile all sends with Temporal and external systems.
Restore from a coordinated recovery point only with an approved recovery plan
and preserved keys. Baseline history is part of deployment state.

## Reviewing a forward migration

```sh
dotnet tool restore
dotnet restore WionAgent.sln --locked-mode
dotnet ef migrations add Name --project src/Persistence/Database.Migrations --context PlatformDbContext
dotnet ef migrations has-pending-model-changes --project src/Persistence/Database.Migrations --context PlatformDbContext
dotnet ef migrations script --project src/Persistence/Database.Migrations --context PlatformDbContext --output platform-migrations.sql
sha256sum platform-migrations.sql
```

Review the regular SQL artifact and include any PostgreSQL-specific DDL and
privilege changes in the migration. Capture the expected post-migration catalog,
register it in the migrator, and verify both fresh and adopted starting states.
Update the compatible history window for each host release and deploy with the
migration job. EF's idempotent SQL wrapper indents dollar-quoted function
bodies, so this release uses regular provider commands inside its own verified
transaction. See the [phase evidence](../../docs/validation-persistence/README.md)
for tool versions, artifact hashes and verification results.

[Legacy scripts](legacy) retain their original bytes for an approved
historical upgrade and disposable equivalence tests. Check them with
`cd deploy/postgres/legacy && sha256sum -c SHA256SUMS`.
