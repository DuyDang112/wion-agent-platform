# v2.3 refactor validation

## Phase 0 — v2.2 baseline

Baseline revision `345d5ff14c7f55ff37da1681c7d2ec0b96c2761d` matched `origin/main`.
The checkout contains the v2.2 MCP and OpenIddict implementation. Its prior
[validation report](../validation-v2.2/README.md) is separate from these results.

The run used .NET SDK 10.0.405 under the `global.json` 10.0.100/latestFeature pin,
Docker 29.10.1, Compose 5.8.1, PostgreSQL 17.4 and Temporal CLI image 1.9.1
(server 1.32.0). Locked packages include Temporalio 1.23.0, Npgsql 10.0.0,
OpenIddict 7.10.0 and MCP ASP.NET Core 1.4.0. The aggregate SHA-256 of
`git ls-files '*packages.lock.json' | xargs sha256sum` for the 25 unchanged
baseline lockfiles is `4495e6e1eefd909b60c2d166e631b5ad2f52bb9ce39b73f28b86abfb3e17ddca`.

| Check | Observed result |
| --- | --- |
| `dotnet restore WionAgent.sln --locked-mode` | Passed with all 25 projects restored. |
| `dotnet build WionAgent.sln -c Release --no-restore` | Passed with zero warnings and errors. |
| Release workflow and runtime unit suites | 59 and 17 passed respectively. Zero failures or skips. |
| `CONFIGURATION=Release bash tests/run-e2e.sh` | 91 passed against fresh PostgreSQL and Temporal. Zero failures or skips. Includes worker kills after claims, duplicate dispatch, approvals, shared worker topology, IAM and reconciliation. |
| Combined Compose build and startup | Control Plane, Identity API, ERP and order samples, PostgreSQL, Temporal and five workers healthy. Bootstrap exited successfully. |
| OpenIddict protocol and protected ERP MCP smoke | Both passed with Control Plane and ERP resource validation, including client rotation, revocation, duplicate admission and persisted execution output. |
| Local-auth Compose demos | Standard, multi-tenant and enterprise governance demos passed. |
| Fresh database permissions | Model catalog and provider/MCP SQL checks passed. |
| Focused Temporal notification rerun after adding replay assertions | Six passed, including in-memory replay of both live approval waits and the completed Signal and Update histories. |

The preflight updates the E2E runner to honor `CONFIGURATION` while retaining
its Debug default. Historical v1.9 verification was waived by the user. The
v2.2 baseline uses mock models and synthetic MCP/HTTP services.

### Compatibility fixtures

The [dag-v1 plan](fixtures/dag-v1.plan.json) and [dag-v2 plan](fixtures/dag-v2.plan.json)
preserve the exact published bytes. The [dag-v2 manifest](fixtures/dag-v2.manifest.json)
was reconstructed from separately selected version UUIDs and hex digests, the
checked-in queue contract and the verified compiled plan. Its exact SHA-256
matched the published manifest.

| Fixture | SHA-256 |
| --- | --- |
| `dag-v1.plan.json` | `a38bc373a8024f43a7674ba9c6bb81ba65defe9c1b1855652c5a5b059ea44718` |
| `dag-v2.plan.json` | `6ae53062028461903c525ffd5a4b9cf16adcf55b4cc4d0e35834a92235bc6320` |
| `dag-v2.manifest.json` | `29d2fd7664b94276bb36d749a582feeb13411266d3fa8a190f01ca0825b62cfd` |

The actual histories remain in the isolated Temporal server. The checked-in
event projections contain only event sequence and type. Automatic approval
review rejected exporting full history payloads and the raw stored manifest.
The [approval-wait projection](fixtures/approval-wait.events.txt) ends at the
first timer of the [completed approval](fixtures/approval.events.txt).

| Scenario | Synthetic workflow ID | Temporal run ID |
| --- | --- | --- |
| Approval wait and completed approval | `wionagent/83e30858b13f44a5b60b19bb813386ba/e6d8508e317c42278fa62a5bb0ea0367/01d7f45e67d04c0290a06077a2218c93` | `01a296e9-7a65-7e07-83a7-39aca60b0cd2` |
| [Uncertain mutation](fixtures/uncertain-tool.events.txt) | `wionagent/d40a9ab8d35246b1971cdca905a66c2a/70769f642d90404fb322608d84d27f14/67a71ff5259c4732b8c30a4260a1ca2a` | `01a296e8-39e1-7f3f-a335-6860454b4db1` |
| Pending model ledger | `wionagent/d40a9ab8d35246b1971cdca905a66c2a/70769f642d90404fb322608d84d27f14/6d1e015ecb774920a8aa9e2e2e835d33` | `01a296e8-7909-778c-98b9-3fb7cd6d286e` |

The uncertain receipt at step `record` has capability version
`277c03fd-faf3-3c81-416b-3662ed6ab0a8`, invocation
`247a1ce6-a9aa-b62e-7f81-4abf17704b55`, dispatch attempt 1, and action key
`wion:d40a9ab8d35246b1971cdca905a66c2a:70769f642d90404fb322608d84d27f14:67a71ff5259c4732b8c30a4260a1ca2a:247a1ce6a9aab62e7f814abf17704b55`.
The separate pending-ledger run has two `UnknownOutcome` calls with accounting
`pending`. The two UTC December 2026 reservations are 0.00768 USD each with
zero usage settled. Both pin price version `60000000-0000-4000-8000-000000000001`.

## Phase 1 — worker consolidation

The four v2.2 execution applications were replaced by Execution.Agent.Worker and
Execution.Task.Worker. The Task Worker runs workflow, activity and tool
registrations with separate pollers, credential selection and slot budgets.
DurableDispatch.Worker remains independently deployed. Temporal workflow types,
activity names, queue identities and all six SQL migrations were preserved.

| Check | Observed result |
| --- | --- |
| Locked restore and Release build | Passed across 23 projects. Zero build warnings and errors. |
| Unit tests | 59 workflow and 17 runtime tests passed. |
| Full regression suite | 93 passed on a fresh isolated execution database and Temporal namespace. Zero failures or skips. |
| Focused cohosted-pool rerun | Both cases passed. Revoking the tool grant removed its assignment and left workflow/activity ready. With both configured tool slots handling delayed effects, an approval completed. Killing the Task Worker then produced two unknown receipts with exactly two downstream effects and sends. |
| Exact v2.2 history replay | Four in-memory replays passed using the current interpreter and the existing isolated Temporal server. Pending approval prefix (53 events), completed approval (83), uncertain mutation (41), pending model ledger (38). |
| Coordinated replacement on populated v2.2 stores | Started two synthetic runs on v2.2 and waited at approval. Stopped old execution workers and started the new images. The same two histories resumed through native Signal and Update respectively, used two model calls each, and retained the same manifest digest `37fc502d5b35b5d0f4d6a2c4e02b628d3de8dc8357320acfdca24edac7668155`. Duplicate approval submissions left one workflow start per run. |
| Demo regressions | All three local-auth demos, OpenIddict protocol smoke, and protected ERP MCP smoke passed with the new execution images. The Task Worker probe reported HTTP 200 and 11 assigned projects in each logical pool after the demos. |

Local Compose image IDs were
`sha256:6cc5d25342847892c0453e80a94d3097b8543a8bc4e9ee79bbde7cd33b4b0af3` (agent)
and `sha256:416baf2efb65026252d5119bbc236d4a98d4c14eaaae4b9f33da10234fcf2ee2` (task).
Production rollout guidance uses a coordinated drain. The controlled approval
trial verifies the specified old-history cases on synthetic data.

## Phase 2 — shared task runtime

The activity and tool registrations now share one task adapter. Preparation,
the runtime's pinned capability/input verification, and the existing journal
all use the same activity scope. Legacy custom handler descriptors keep their
exact content pins. Tool adapters invoke the existing governed tool contract
and confirm its receipt before releasing a result to the journal.

| Check | Observed result |
| --- | --- |
| Locked restore and Release build | Passed with zero warnings or errors. No new NuGet packages. Runtime.Tasks references only Runtime.Abstractions and Workflow.Definitions directly. |
| Pure tests | 64 workflow and runtime-contract tests and 17 runtime unit tests passed. New coverage verifies registration consistency, input identity and schema, and deterministic output identity. |
| Full regression suite | 93 passed on fresh Phase 2 PostgreSQL and Temporal scopes. Zero failures or skips. |
| v2.2 compatibility | Both persisted legacy plan digests matched the baseline. The four exact v2.2 history cases replayed again. |

## Phase 3 — authoring contracts and compiler

Strict task and HTTP connection documents use bounded typed fields. The compiler
normalizes task steps to the existing activity or tool route and emits
`dag-v3` only when a task alias is present. Registered MCP aliases reuse the
exact registry capability. Legacy definitions omit optional task members,
preserving both prior compiler versions and their canonical bytes. Task graph
publication is gated during this phase.

Locked dependencies built in Release with zero warnings and errors. All 79
workflow tests and 17 runtime tests passed. New tests cover exact legacy plan
and manifest bytes, typed YAML/JSON literals, exact references, MCP identity,
HTTP binding, mutation approval, unsupported exposure and strict YAML input.
All 19 affected authoring, draft, idempotency, workflow and approval E2E cases
passed. The same four exact v2.2 history cases replayed with the new reader.

## Phase 4 — project registry and migration

Migration 007 adds forced-RLS tables for HTTP connection and operation versions,
task bindings, and independent CAS permissions. Canonical task bytes remain in
the existing capability catalog. Connection credentials are encrypted with the
scoped credential vault. Workflow authoring accepts exact task version/digest
pins, and declarative workflow publication remains gated.

Locked restore and Release build passed with zero warnings and errors. All 79
workflow and 17 runtime unit tests passed. On the first focused E2E run, a new
task version reused a legacy capability reference and failed graph compilation.
Task publication now rejects that collision. All ten affected E2E tests
passed on the final fresh 001–007 install, including duplicate reference, draft
CAS, credential authorization, tenant isolation, version grants, revocation,
and existing authoring and MCP behavior.

Applied only 007 to a populated 001–006 database with no active client
sessions. Aggregate comparisons preserved 139 manifests, 229 ledger events,
37 tool receipts, 130 outbox records and three pending holds. All five new
tables had forced RLS. The runtime role lacked permission writes and the control
role could rotate credentials without updating immutable connection versions.

## Phase 5 — governed external tasks

HTTP tasks bind primitive fields to the approved operation and use the existing
`IToolInvoker`, dispatch permit and signed-off artifact/receipt transaction.
New HTTP claims persist a fingerprint for the exact operation, mapped request
and input reference. Registered MCP task aliases reuse the existing capability
ID, registry grant and protected invoker.

Locked restore and Release build passed. The focused suite passed all 19
retained registry, MCP, connector, scope, and worker cases. The new HTTP case
initially used a fixture without explicit route membership and then a fixture
admission shortcut without the feature flag. After moving it onto the scoped,
feature-enabled API, the case passed. It verified no dispatch for invalid path
binding, no redirects, unknown receipts for invalid responses or lost
confirmation, zero effects after approval rejection, one confirmed effect on
success, and one durable effect after killing the Task Worker. Revoking the
task grant denied fresh admission.

The synthetic connector persisted scoped action-key idempotency in PostgreSQL.
No real business service or provider was used.

## Phase 6 — bounded deterministic evaluation

Rules, ordered FIRST decision tables, flat projections and validation use
typed bounded programs and exact primitive schemas. The interpreter operates
on already scoped JSON and produces deterministic output bytes. The executor
saves the usual step artifact under the existing lease. SDK Task nodes use
the same declarative reference as YAML.

Release build passed. After correcting the Unicode escape expectation in the
golden test, all 85 workflow tests and 17 runtime unit tests passed. The seven
affected E2E cases passed, including same-byte rule output across fresh runs,
duplicate admission, zero model calls or spent/reserved usage, and execution
with the legacy order module disabled.

## Phase 7 — declarative examples

The HTTP YAML demo imports and publishes the scoped connection and operation,
rotates its disposable credential through the vault, pins and grants the tasks,
and publishes its workflow through the Control Plane. All four routes passed on
the built local Compose images: approved, rejected, ineligible, and expired.
Each run had one confirmed HTTP receipt and zero model calls or ledger entries.
The Task Worker ran with the legacy order module disabled.

The protected ERP smoke passed through both the original MCP node and a
declarative task alias. Each path had one authorized downstream receive across
duplicate admission. The alias smoke also verified that a revoked task grant
denied fresh admission. The OpenIddict protocol smoke passed against the same
isolated Compose stack. Its discovery check now tolerates a cold-start
connection reset while waiting for readiness.

The compiler continues to reject new agent exposure. Existing read-only
functions still use the metered, in-process invocation path.

The full Release suite passed on a fresh PostgreSQL database and Temporal
namespace: 96 E2E tests, zero failures or skips.

## Phase 8 — release verification

Implementation revision `1eadbe9c41ebd41b502e01cd69a3aaa1b90b8044`.
The [v2.3 guide](../V2.3.md) documents the API, configuration, offline
rollout and rollback. The [architecture diagrams](../../architecture.MD)
show the deployed applications, authorization and receipt boundaries.

The final review added a transactional human administrator check for connection
and grant changes, exact-reference MCP reads, and a uniqueness check across MCP
registrations and declarative tasks. Step completion now checks live task grants
under the project-policy lock. The new E2E case revokes a rule grant after its
artifact is written and verifies a durable failed step with no released output,
model calls or reserved usage. HTTP transport tests use a deterministic handler
to verify the fixed method and mapped request, stable idempotency key, altered
input rejection, and bounded response handling.

| Check | Observed result |
| --- | --- |
| Locked restore and Release build | Passed with zero warnings or errors, including an independent build in a separate artifacts directory. |
| Workflow and runtime unit suites | 85 workflow tests and 27 runtime tests passed. Zero failures or skips. |
| Focused Release E2E | Five passed on a fresh DB and Temporal namespace, including release-time revocation, HTTP process failure and the prior MCP registry workflow. |
| Full Release E2E | 97 passed on a fresh 001–007 execution database and Temporal namespace. Zero failures or skips. Includes all 91 baseline E2E cases. |
| Exact legacy histories | All four in-memory v2.2 replays passed again, with 53, 83, 41 and 38 events. |
| Fresh and populated execution DB | Fresh 001–007 passed. The offline populated v2.2 verification and preserved state aggregates are in Phase 4. The model catalog and provider/MCP permission scripts passed on the built local stack. |
| Declarative HTTP demo | Approved, rejected, ineligible and expired all passed. Four confirmed HTTP receipts, zero model calls or ledger entries. |
| Identity and protected ERP MCP | OpenIddict protocol smoke passed. The legacy and declarative MCP paths each received one authorized lookup after duplicate admission. Revocation denied fresh declarative admission. An actual expired token and a token minted by a separate issuer using the test signing keys were rejected. |
| Legacy Compose demos | Standard collaboration, multi-tenant isolation and enterprise governance passed on the built images. |
| Container packaging and readiness | Compose passed configuration validation, locked restore, Release publish and start of all eight executable images. Bootstrap exited successfully. Agent Worker, Task Worker and Durable Dispatch returned HTTP 200 on readiness. All three Task Worker pools were ready with 14 assigned projects each. Identity returned HTTP 200 on health. |
| Worker failure checks | Startup with the enabled tool pool credential missing failed closed. A run queued with the Agent Worker killed had no model calls, ledger entries or reserves before replacement. The replacement completed its three expected slots for 0.00552 USD with zero open reserves. The full E2E suite also killed the Agent Worker after one or two committed claims and verified pending holds and no second dispatch. |

### Candidate images

These local image IDs identify the built and started containers from the
implementation revision above.

| Executable image | Local image ID |
| --- | --- |
| Execution.Agent.Worker | `sha256:4b157f0255e0581bcc12fc9e2d6dd284bee4cfac1be145937366a012d2e70fad` |
| Execution.Task.Worker | `sha256:957604926265be1874768e693b3d411ce17e6fd5c9dcdfb21418119049509d8f` |
| DurableDispatch.Worker | `sha256:02ae61e8aa7499caf7124e2031d95e3a1172dfb4f2b3ea2c11ff0e3f4725c578` |
| ControlPlane.Api | `sha256:f6e8e08573fb2a44dbab84ac6b6f62ec947b03e0be6311378ed4554836fe6dad` |
| ControlPlane.Bootstrap | `sha256:b3d94c7f05ed578e25ce822f2039e0faedb6afcf3cd27e7e2a5dba2af8d977b9` |
| Identity.Api | `sha256:ec419611d837eadd3eb6c8418e7d01cb89abbb0f661d2a232ffa8f38b8d8476c` |
| Synthetic order connector | `sha256:baba6e3d1a1877903c7b071a14ef85050d9553998c609a65bf59db78b9d27664` |
| Protected ERP MCP example | `sha256:a6353dd1afa916421de3fe33fec1c67af0f9794239ac1bb3727cd49fb7e63274` |

### Validation scope

The baseline's four model adapter configurations remain available. Automated
validation used mock inference and synthetic HTTP/MCP services. Live provider
traffic, vendor MCP connectors, production load and quota, HA/DR, Kubernetes
rollout, and an independent security audit were outside this validation.
Historical v1.9 validation was waived. Full raw Temporal history and manifest
export remained blocked by automatic approval review. The replay checks ran
against the isolated Temporal histories in memory and the repository retains
the approved metadata and canonical fixtures. This remains a development
candidate. No validated release ZIP was published.
## Worker and task preflight on the migrated platform

Persistence cutover commit `1bfbe71` established the platform EF migration
chain. The [persistence validation report](../validation-persistence/README.md)
records the byte-identical schema comparison and populated adoption checks.
The existing HTTP connection, operation, task version and grant tables are
part of that baseline. Future changes to that storage use a forward migration
in the platform chain.

The current source has two execution worker applications and the independent
dispatcher. Runtime.Tasks depends on Runtime.Abstractions and
Workflow.Definitions. The compiler emits `dag-v4`. The Task Worker binds
`wionagent.execute-task.v1` with the task credential and separate control and
execution capacity. The focused Release preflight on a fresh EF-managed
database and Temporal namespace passed seven cases covering worker
failure and saturation, task registry and revocation, protected MCP,
deterministic rules, and one durable downstream mutation effect. Two cases
failed when a targeted run reused a database with earlier shared templates.
All seven passed with fresh templates and a separate Temporal namespace.

The historical plan and manifest blobs from Git revision
`a8574b8` match the three recorded compatibility hashes. The current catalog
checks the active compiler version and rejects earlier compiled plans. Prior
in-memory replay evidence applies to the earlier worker revisions recorded
above. The rollout decision is the current `dag-v4` contract. Drain earlier
queues before replacing their workers and retain historical data for audit
and coordinated recovery. Use the platform EF migration chain for deployment.

The optional ERP token validation smoke also passed on the migrated stack.
A token signed by the shared synthetic key was rejected for its alternate
issuer. A previously accepted token was rejected after actual expiry.
