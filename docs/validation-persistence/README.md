# Platform persistence validation

## P0 baseline

The baseline is the current checkout with the unified Agent and Task pools. Its
Git HEAD was `a8574b89360450281adca5b47dbcdbf7dc7c5104` and its working tree
included existing unpublished changes, including historical schema script 008.
Before this work, the SHA-256 of `git diff --binary HEAD` was
`5a38008c7fb441c72b96eb1d6c4b730ca31ac05b81df82492e71ebb5e3f8f58f`.
The SHA-256 of the sorted untracked-file checksum listing was
`a847903be5d186149daab01061489e3ffc995d353c476193d276b3e5ac36490e`.
Git revision `345d5ff14c7f55ff37da1681c7d2ec0b96c2761d` is the historical v2.2
baseline with scripts 001–006 and separate Identity EF migrations. Its
[validation evidence](../validation-v2.2/README.md) belongs to that checkout.

The tools used were .NET SDK 10.0.405, Docker 29.10.1, Compose 5.8.1, PostgreSQL
17.4, and Temporal CLI 1.9.1 with server 1.32.0. The reference DB encoding was
UTF8 and its collation and character classification were both `en_US.utf8`.
The baseline pins Npgsql 10.0.0, the Npgsql EF provider 10.0.0, EF design
10.0.16 and Temporalio 1.23.0. The lockfile checksum listing hashes to
`d8b9e6a39d95addb52fcf43608d045ea401a89f8a33e852c9dee0e5963e79070`.

| Check | Observed result |
| --- | --- |
| `dotnet restore WionAgent.sln --locked-mode --force` | Passed for 24 projects outside the sandbox. The sandboxed restore could not access NuGet. |
| `dotnet build WionAgent.sln -c Release --no-restore` | Passed with zero warnings and errors. |
| Release `dotnet test` for Workflow.UnitTests and Runtime.UnitTests with `--no-build --no-restore` | 85 and 27 passed, zero failures or skips. |
| Release `dotnet test tests/WionAgent.Execution.E2E.Tests --no-build --no-restore` | 97 passed in 4.87 minutes against fresh PostgreSQL and Temporal, zero failures or skips. |
| `docker compose up -d --build --wait` with the declarative-refund overlay and project-specific loopback ports | Passed. Bootstrap exited successfully and the services started on fresh named volumes. |
| `bash tests/smoke/smoke-http.sh` | Passed six synthetic routes. Task-only routes persisted a confirmed HTTP receipt with zero model calls and usage ledger events. The eligible review used one mock model call. |
| Model catalog and provider/MCP permission SQL | Both passed against the populated demo database using `psql -X -v ON_ERROR_STOP=1`. |
| Identity and ERP Compose overlay, `python3 tests/smoke/test_openiddict.py`, `python3 tests/smoke/test_erp_mcp.py` | Passed. The protected task produced one ERP receive across duplicate admission, confirmed its original capability receipt, and denied fresh admission after revocation. |

The E2E environment used the images and health checks from
`compose.test.yaml` under a separate Compose project with host ports 56434
and 58235. The baseline fixture applied the unchanged 001–008 sequence with
`WION_TEST_E2E=true` and `WION_TEST_INITIALIZE=true`. The demo used separate
volumes, image tags and host ports from existing deployments.

## Reference database

Scripts 001–008 ran once in lexical order against a second empty database in
the disposable PostgreSQL cluster. The command used `psql -X -v ON_ERROR_STOP=1`.
A complete platform structure dump was captured using
`pg_dump --schema-only --schema=control --schema=execution`, with owners and
ACLs. Its SHA-256 was
`649cdeca36f2976de7bfa38403475f3bfdc202a71d10bf7da50feac24141670e`.
A `pg_catalog` extract inventoried columns and defaults, all named constraints,
principal keys, referential actions, and index definitions and predicates.

| Script | SHA-256 |
| --- | --- |
| 001 | `b6946bfc76ca3a9395232a6afc4c9456db24f81de4156bbfa5e3e4ee73e2d60f` |
| 002 | `17957c502e5b451f997a168b7e25688933c94f7b8c9d87b16e6fe56f612a8c07` |
| 003 | `8d0298a1319c9e2aa89b9a5de513fb0fdd57e58eb8aea2ba659fa7f0b24208a5` |
| 004 | `3a0eae5526bcd4c2eb087563867107ccb5bd6ae25187985c8bdecc6e825c6a68` |
| 005 | `f2d684ab1d75555b5cb532f2565ecbd4275c65bcfb8b35767d83c03d29bdfbe1` |
| 006 | `10a6302d02fa13e9480f17f982e3116576472d7362381554bbed5e52f63c4728` |
| 007 | `3e250a1b7b12bb61314dc49fa5c4bd930566f0a0800ed6bfd9b2d0cdd0f708df` |
| 008 | `359a68e1fc8fd3bf0b6daca81b5ed7692ff8e6eed986e8c325f6f2de13ba91d0` |

The final shape has 11 control and 39 execution tables, 396 columns, 50
primary keys, 10 unique constraints, 52 foreign keys with NO ACTION, 120
checks, 13 independent B-tree indexes and one generated-always identity
sequence on `control.platform_model_audit.id`. The only extension is
`plpgsql` 1.0. Forty-six tables have enabled and forced RLS with 46 policies.
The four exceptions are the global model catalog and audit, and the worker
pool templates and topology. There are 11 user triggers and 10 functions,
including seven security-definer functions with fixed search paths. The
monthly usage trigger runs AFTER INSERT and its function runs with the invoking
role. It selects the original claim month in UTC, updates org then project,
and raises `W1901` on cap violation.

Both application roles are login roles with no memberships, superuser,
BYPASSRLS, CREATEDB or CREATEROLE. The disposable `wion` role owns the schemas
and security-definer functions. In the platform roles' effective ACL, API and
worker privileges differ at both table and column level. For example, a worker
may update approved MCP refresh columns and budget counters, and the Control
role uses separate column grants for enable and revision changes.

Fresh topology contains one shard for each of `agent`, `task`, `operator` and
`dispatch`. The two built-ins were enabled at revision 1.

| Model version | Price version | Model digest | Price digest |
| --- | --- | --- | --- |
| `50000000-0000-4000-8000-000000000001` | `60000000-0000-4000-8000-000000000001` | `01a04bc8518edbf93940777f3f5fca173e9bc3004b4d60c6c2e7c711ef6c6cd7` | `9de9b7d686d4db6d6ccaa01ad84647e88f1c9f2e668d7839f58da9f36ef3a2cb` |
| `50000000-0000-4000-8000-000000000002` | `60000000-0000-4000-8000-000000000002` | `95a2099f8827d17d07e010dd85de696233a3390e4502b2996f5ec8b282885ff9` | `6b00570b3ce19e03957d54d6d5001c15e417a69fe8910bbdaaad5b60d4a78c30` |

## Existing write authority

| Area | Current write path and invariants |
| --- | --- |
| Directory, membership, drafts and audit | Control vertical slices use explicit scope and CAS. `ControlReadContext` is a keyless query model over bounded projections on the Control-role pool. |
| Publication, deployment and governance | Publication pins exact canonical text and IDs. Live governance grants govern admission and send. SQL retains the project-policy and model lock order. |
| Admission and dispatcher | `PostgresRunStore` inserts the run, encrypted input and start outbox command in one transaction. `PostgresOutbox` uses `SKIP LOCKED` and fences, with Temporal RPC after claim commit. |
| Attempts and output release | `RunActivityAuthorizer` binds project, credential and attempt. `DynamicStepJournal` checks receipts, artifact identity and live policy before accepting output. |
| Model calls, budgets and ledger | `PostgresModelCallStore` commits reserve, claim and ledger in one transaction. Settlement joins the exact receipt and fence and preserves org-before-project accounting. |
| Approvals and tool receipts | Approval and outbox notification are atomic. `ToolCallStore` commits the send permit and confirms with the encrypted output in a separate transaction. |
| Scope checkout | Both `ControlConnectionPool` and runtime `Db` use session settings `wion.org` and `wion.project` per checkout. Their data sources reject unsafe connection-pool settings. |
| Identity | Identity.Api owns its separate PostgreSQL database and migration history. |

## Populated reference

After all E2E processes stopped, PostgreSQL cloned the synthetic E2E database.
The clone retains 96 runs, including pending work, 95 model receipts, 28
approval records (two pending), 46 tool receipts, 431 encrypted artifact rows,
473 published versions, 132 deployments, 125 outbox rows, and 187 ledger
events. Three unknown model receipts have pending accounting, and four
committed calls have reserved accounting. Four project model grants and two
task grants are disabled. In the clone, one settled model receipt was set to
failed to exercise that state with its existing ledger. One disabled legacy
provider credential was added at revision 7.

[The digest query](populated-digests.sql) records one count and aggregate hash
per platform table, with UTC timestamps, hexadecimal binary representation
and sorted row hashes. It is intended for a small disposable fixture. The
50-table output hashes to
`f69cf00c5a275368aa706be26162a84fd34c4c16d1643e5ffd0c0074d0c906f5`.

## P1 shared relational model

`dotnet tool restore`, locked solution restore, and the Release build passed.
`dotnet ef dbcontext script` generated SQL from the migration context. Applying
the script in a disposable PostgreSQL database matched 175 relational dump
objects against the legacy reference, including all 50 tables, the sequence,
the foreign keys and the independent indexes. The approval command's nullable
unique key is modeled as a unique index because EF alternate keys require
non-null values. The baseline migration will attach that index to the exact
PostgreSQL unique constraint. The model also uses the historical
`cardinality(permissions) BETWEEN 1 AND 4` expression to preserve PostgreSQL's
stored expression structure. Runtime startup still used the legacy authority
during this check.

## P2 fresh EF baseline

The migration ID is `20261221081947_InitialPlatformBaseline`. The EF model
drift check passed. Role provisioning ran in a separate empty PostgreSQL
cluster and created both non-owner roles. The regular EF migration SQL then
applied to an empty database in that cluster. Its SHA-256 was
`a43a069c16484b3070a49e82d6487e5966a3374d1e161b2c4de6f96f36a6c894`.

`diff -u` found zero differences between the two platform-only schema dumps.
That comparison covers the nullable unique constraint, function bodies,
owners, schema and column ACLs, RLS flags, policy definitions and triggers.
The fresh database matched both built-in model and price digests and the
four topology rows. EF recorded product version 10.0.16. Bootstrap and both
model catalog and provider/MCP permission suites passed after local
membership provisioning was enabled.

EF's idempotent SQL wrapper indented the statements inside dollar-quoted
function bodies in the first comparison. The regular SQL artifact preserved
the exact stored definitions. The deployment runner uses regular provider SQL
with its own verified history and transaction.

## P3 migration and adoption

The deployment executable applied the baseline to an empty role-provisioned
database, verified the managed contract, and returned successfully on repeat
migration. A separate fresh install passed with a database owner that had
BYPASSRLS and lacked superuser, CREATEDB and CREATEROLE. Both application roles
could read the history and received permission errors on history deletes and
permanent execution-schema DDL.

The first adoption attempt rejected the E2E database's additional synthetic
connector schema. A second disposable copy excluded only that connector
fixture. Regular migration rejected the known legacy state and directed the
operator to explicit adoption. Legacy verification, explicit adoption,
repeated adoption and managed verification then passed. Before and after
outputs from the 50-table digest query were byte-for-byte identical. The
aggregate SHA-256 remained
`f69cf00c5a275368aa706be26162a84fd34c4c16d1643e5ffd0c0074d0c906f5`.

Isolated cases rejected a wrong target, partial schema, missing forced RLS,
missing policy, widened grant, disabled budget trigger, altered built-in
hash, unknown migration history and a competing advisory lock. The rejected
legacy cases had no history table. After the blocking transaction ended,
read-only verification passed. A temporary copy of the source applied a
probe forward migration to both fresh and adopted clones. Their resulting
catalog fingerprints matched. An injected exception after probe DDL left
the original history and schema intact. The test-only migration remains
outside the platform chain.

[The structural catalog query](../../src/Persistence/Database.Migrations/Sql/SchemaContract.sql)
is reproducible with `psql -X -qAt -v ON_ERROR_STOP=1`, using
`PGOPTIONS='-c search_path=pg_catalog'` and connecting as the platform owner.
The accepted fingerprints are stored as embedded release inputs. They include
the PostgreSQL locale, role privileges and application-object owners.

## P4 scoped persistence

Locked restore and Release build passed. Eleven targeted E2E cases passed on
EF-provisioned PostgreSQL and real Temporal, covering draft CAS and scoped
reads, four independent workflow paths, unknown connector outcome, and the
shared transaction test. The test alternates two tenants in a size-one Control
pool, checks unbound RLS after reset, and enlists an EF read in the same
transaction as an explicit SQL write. It verifies read-your-writes, commit,
rollback and cancellation against durable rows.

The first focused run exposed that EF's runtime type-mapping lookup cannot
initialize on a standalone canonical model. The projections now read the
explicit relational store types from the canonical configuration. The full
focused set passed on the next run.

## P5 deployment and fixture

The new Compose chain started PostgreSQL and role provisioning, completed the
migration job, then completed bootstrap. The Execution-only profile launched
the Agent Worker, Task Worker and Durable Dispatch with HTTP 200 readiness
and no Control Plane API container. Eight targeted fixture cases then passed
against a fresh migrated database and a separate Temporal namespace. This
included direct admission and workflow completion without starting the API.
A second fixture invocation passed using managed verification against the
same database. Connector effect data now lives in its own disposable test
database so platform schema verification can reject unexpected schemas.

The earlier Compose demo provided an existing 001–008 volume. After admission
stopped and the synthetic runs drained, the regular migration job returned
exit 1 and Compose blocked bootstrap. Explicit verification and adoption
then passed. The 50 platform table digests were unchanged, with SHA-256
`3876aa7b15ee7364a39dc52b467ebc9cd06a79b9e777e64770bb59c763bc9383`.
The PostgreSQL and Temporal named volumes retained their original identities.
The new migration job and bootstrap exited 0 during restart on those volumes,
and all three replacement execution probes returned HTTP 200 again.

## P6 regression and deployment checks

| Command or scenario | Observed result |
| --- | --- |
| Locked restore and Release solution build | Passed for 26 projects, zero build warnings or errors. |
| Release workflow and runtime unit tests, and EF model drift check | 85 workflow and 27 runtime passes, zero failures or skips. EF reported no pending model changes. |
| Release `dotnet test tests/WionAgent.Execution.E2E.Tests --no-build --no-restore` against isolated PostgreSQL and Temporal | 100 passed in 5.27 minutes, zero failures or skips. The same isolated database first passed the two focused cases and then exercised repeat migration during the full suite. |
| Latest focused migration tests | Both passed again after adding original-key decryptability and wrong-key and wrong-scope denial. Artifact and legacy provider credential ciphertext bytes were identical after adoption. |
| Billing and crash checks | The monthly trigger settled the original UTC claim month across a rollover, ignored duplicate events and atomically rejected an over-cap reserve with `W1901`. Existing concurrency, dispatcher, approval, model claim and Task Worker kill tests passed. |
| Full local Compose, `bash tests/smoke/smoke-http.sh`, model and MCP permission SQL | Four task-only refund routes, two agent-review outcomes, and both permission checks passed. The API and three execution probes returned HTTP 200. |
| Compose with Identity and ERP, `python3 tests/smoke/test_openiddict.py`, `python3 tests/smoke/test_erp_mcp.py` | Both passed on the migrated platform database. Identity used its own freshly provisioned database. Protected MCP proved exact receipt persistence, one downstream receive after duplicate admission, and revocation. |
| Kubernetes migration Job | YAML parsed. A Kubernetes rollout was not exercised. |

The first demo readiness probe hit a connection reset during startup and
passed on retry. The initial Identity smoke used mismatched remapped issuer
ports. Identity correctly rejected issuer changes on that initialized test
store. Correcting the overlay and using a separate disposable Identity
volume resolved the issue while retaining the platform and Temporal volumes.

Model calls used the mock provider. The HTTP and MCP connectors were synthetic.
No production load or live vendor provider checks were run.

## P7 archive and final verification

`sha256sum -c SHA256SUMS` passed from the archive directory for all eight scripts. Compose and the normal fixture have no
legacy schema initialization path. The legacy archive remains in use for
historical procedures and isolated equivalence and adoption tests.

The final locked restore, Release build and EF pending-model check passed.
A clean copy of the staged source also passed locked restore and Release
build with zero warnings and errors. Runtime and demo verification used the
current working source with the existing unified-task cutover changes
described in P0.

The complete Release E2E suite passed again on a newly created Compose
PostgreSQL and Temporal project, with local role provisioning and the real
fixture migrator. All 100 tests passed in 5.29 minutes, with zero failures or
skips. The final platform schema dump remained identical to the legacy
reference. Direct checks in the built Compose stack confirmed that OpenIddict
tables existed only in the Identity database and the execution schema
existed only in the platform database.

The final generated migration SQL retained SHA-256
`a43a069c16484b3070a49e82d6487e5966a3374d1e161b2c4de6f96f36a6c894`.
The tested local migration image ID was
`sha256:9db37c79c38fcc238a7f51a4a0510aae4c778a9a4c34acdc342f50a6fc8478bb`.
The [runbook](../../deploy/postgres/README.md) records supported database
states, the explicit adoption path, review commands and recovery ordering.

## Current deployment on shared PostgreSQL

The rollout introduced the unified Task Worker contract. The
historical SQL directory was removed from the active tree. Git revision
`1bfbe71` retains the original scripts and their checksums. The adoption test
now provisions its disposable fixture through Database.Migrations and
removes only the fixture's EF history to simulate the independently verified
pre-EF schema. The historical comparison and populated adoption in P2–P5
used real 001–008 installations.

Temporal Server 1.32.0, its schema tool and its UI run through the shared
Compose configuration. PostgreSQL `postgres:5432` serves the platform,
Temporal workflow state and Temporal visibility in distinct databases.
Temporal owns its stores with the dedicated `wion_temporal` role. The
platform history exists only in the platform database. The Temporal SQL
versions were 1.19 for workflow state and 1.14 for visibility. Direct checks
confirmed platform runtime and Control roles lack the tested cross-store
connection grants. Provisioning rejected a populated platform test database
with missing Temporal stores before creating either database.

| Check | Observed result |
| --- | --- |
| Locked Release build, workflow unit tests, runtime unit tests and EF model drift | Build passed with zero warnings or errors. 85 workflow and 27 runtime tests passed. EF reported no pending changes. |
| `CONFIGURATION=Release bash tests/run-e2e.sh` in isolated project `wionagent-postgres-test` on loopback ports 58434 and 60235 | 100 passed in 5.51 minutes, zero failures or skips. Both platform and Temporal used PostgreSQL 17.4. |
| Full Compose smokes on project `wionagent-postgres-smoke` | Six refund routes, both PostgreSQL permissions checks, OpenIddict and protected ERP MCP passed. Temporal SQL Visibility retained all seven workflow records after a server restart. |
| New local project `wionagent-current` | Started after the full test pass. Database.Migrations, Temporal schema, namespace and bootstrap jobs exited 0. The platform verifier accepted history `20261221081947_InitialPlatformBaseline` with EF product version 10.0.16. API readiness and UI responded and all six refund routes passed. |

The first Temporal Server start required mounting its dynamic config file.
After adding that file, the PostgreSQL-backed server and all checks above
passed. The new local stack uses API port 48090, Temporal gRPC port 47233 and
Temporal UI port 48233. The earlier local stack and its volumes remain
available. This deployment used fresh data, mock inference and a synthetic
connector.

## Identity on shared PostgreSQL

The Identity Compose overlay provisions the dedicated `wion_identity` role
and database on `postgres:5432`. Identity retains its own EF history. On a
fresh combined stack, `tests/smoke/test_openiddict.py` and
`tests/smoke/test_erp_mcp.py` passed. Repeating database provisioning and
`Identity.Api --migrate` succeeded. The platform catalog verifier passed.
Database checks confirmed that platform and Temporal roles lacked CONNECT
on `wion_identity`, and that Identity and platform entities remained in
their respective databases.

The new Identity service was then enabled on `wionagent-current` at loopback
port 4894. Identity discovery, sign-in and token refresh passed. Identity's
history contained `20261220074211_InitialIdentity`. PostgreSQL, Temporal and
the Control API kept their container IDs and start times. The Control API
remained ready in its existing local-auth mode. Cross-service OIDC validation
was exercised on the isolated combined stack.
