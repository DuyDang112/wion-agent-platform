# Dynamic workflow & execution tests

Run `bash tests/smoke/smoke-http.sh` against the
[local declarative refund stack](../examples/declarative-refund/README.md).
Run the protected MCP task and OpenIddict smokes against the
[combined ERP stack](../docs/V2.2.md#deployment-and-examples). The
[validation report](../docs/validation-v2.3/README.md) tracks actual runs.

```text
tests/
  WionAgent.Execution.E2E.Tests/
    Infrastructure/   Isolated tenant, DB, process lifecycle, auth, polling
    Scenarios/        One class per operational concern
      Governance/     IAM, model, billing cycles, topology
  smoke/                 Optional HTTP-only Compose demo
  run-e2e.sh             Root Compose with OIDC, Control and Execution
  run-cross-plane-regressions.sh  Process fixture for targeted local-auth HTTP and worker cases
  with-infrastructure.sh Shared disposable PostgreSQL and Temporal runner
src/Workflow/tests/       Compiler, serialization and graph rules
src/IdentityPlane/tests/   Standalone Identity protocol and console checks
src/ControlPlane/Tests/    Standalone authoring, governance, outbox and Console checks
src/ExecutionPlane/tests/  Runtime units, worker/dispatcher and replay integration
src/Persistence/tests/    Platform migration and scoped PostgreSQL integration
```

Use Arrange/Act/Assert; assertions should describe a business invariant. Add graph rules to Workflow.UnitTests, pure runtime policy/crypto/limiter tests to Runtime.UnitTests, DB/Temporal/worker failure scenarios to Execution.IntegrationTests, and cross-plane behavior to Execution.E2E.Tests. Share runtime test setup from ExecutionPlane/tests/Shared. Avoid sleep-based success assertions; wait until the durable point of interest before inducing a failure. Do not add new external provider dependencies to tests; use the deterministic mock. Use fresh IDs every case, and keep destructive scenarios serialized. Fixture's E2E opt-in and isolated database are required.

## Full stack

```bash
bash tests/run-e2e.sh
bash tests/run-e2e.sh --erp
bash tests/run-e2e.sh --browser
```

The root runner starts the same default Compose used for development with
fresh databases, a namespace, isolated ports and disposable credentials. It
signs in through OpenIddict, creates a project and validates, publishes and
admits workflows through Control API. It observes PostgreSQL in a read-only
transaction and queries Temporal history and visibility to check dispatch.
The recovery case stops and restarts the dispatcher around HTTP admission.
The ERP option adds the protected MCP regression and the browser option
runs the combined Console smoke. Use an installed Chrome or set
`WION_CONSOLE_TEST_BROWSER` for the browser option.

## Plane suites and targeted regressions

Build the solution with locked restore before running the .NET suites.

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests -c Release --no-build --no-restore
bash src/IdentityPlane/tests/run.sh
CONFIGURATION=Release bash src/ControlPlane/Tests/run.sh
CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh
CONFIGURATION=Release bash src/Persistence/tests/run.sh
CONFIGURATION=Release bash tests/run-cross-plane-regressions.sh
```

The targeted cross-plane regression runner retains the real Control API,
worker process controls and scoped local authentication used by the governance,
receipt and failure scenarios. It accepts `dotnet test` arguments such as
`--filter FullyQualifiedName~ControlPlaneReconciliationTests`.

The runners create and remove their own Compose projects and volumes. Identity
uses its own database and jobs. Control, Persistence, Execution and the targeted
cross-plane suite use the platform migration job. The worker fixture verifies
the platform history before starting the workers. The synthetic connector uses a
separate temporary database to observe external effects.

Use `bash tests/with-infrastructure.sh MODE COMMAND [ARG ...]` to run a command
with disposable infrastructure. `postgres` starts only PostgreSQL, `platform`
also provisions roles and applies the platform migration, and `temporal` adds a
Temporal server and a namespace. The runner passes the project name in
`WION_TEST_COMPOSE_PROJECT`, the database connections needed by the chosen mode,
and, in `temporal` mode, `WION_TEST_TEMPORAL_ADDRESS` and
`WION_TEST_TEMPORAL_NAMESPACE`. Docker assigns the loopback ports. Set
`WION_TEST_POSTGRES_PORT` or `WION_TEST_TEMPORAL_PORT` to request a specific port.

For manual infrastructure, set `WION_TEST_E2E=true`,
`WION_TEST_ADMIN_CONNECTION`, `WION_TEST_CONNECTION`, `WION_TEST_TEMPORAL_ADDRESS`
and optionally `WION_TEST_TEMPORAL_NAMESPACE` after provisioning the disposable
roles. Run `dotnet test` directly. Set `WION_TEST_INITIALIZE=true` if the fixture
should apply the platform migration. To run Persistence directly, set
`WION_TEST_PERSISTENCE=true` and provide the migrated admin, runtime and control
connections as `WION_TEST_ADMIN_CONNECTION`, `WION_TEST_CONNECTION` and
`WION_TEST_CONTROL_CONNECTION`.

See the [migration and regression evidence](../docs/validation-persistence/README.md).

The retained scenarios also exercise registered HTTP/MCP connectors, mutation approval and at-most-one local send permit, native Temporal messaging, and competing independent dispatch workers. The remote demo is synthetic; a lost external response is not proof that the operation failed.

AdvancedAgentTests for the MAF context/guardrail/function pipeline and multi-slot recovery,
ConversationMemoryTests for consent/recall/compare-and-swap, and one connector reconciliation case.
Unit tests exercise profile validation, deterministic model wire and decoded content checks.
Keep these tests behind the same isolated real-infrastructure fixture; never point the fixture at a business database.

ControlPlane*Tests use the real API in a separate process with non-owner publisher/runtime connections. Swagger, RBAC, cross-tenant, CAS, publish/revoke, admission/approval and settlement are exercised via HTTP.

MultiTenantControlPlaneTests provisions shared worker credential templates
in a fresh disposable database, starts one API and three shared worker processes,
then provisions new projects through HTTP. Use a fresh test database for this
suite (template credentials are random per fixture and bounded). The dedicated local profile runs the same worker binaries with selected pools for independent crash tests.

See [the cutover guide](../docs/V2.3.md#cutover-to-the-unified-task-route)
for the Agent and Task pool migration. The active suite exercises
`dag-v5` plans on the full platform migration chain.

## v2.1 candidate checks (not run in export environment)

- New model/provider/MCP E2E scenarios in Scenarios/Governance.
- Run standalone Identity protocol and console checks with `bash src/IdentityPlane/tests/run.sh`. The cross-plane smoke at `tests/smoke/test_openiddict.py` checks the Identity token contract against `WION_TEST_OIDC_CONTROL_BASE_URL`. See the [Identity guide](../src/IdentityPlane/README.md) and [ERP stack commands](../docs/V2.2.md#deployment-and-examples).
- Do not count historical v2.0 results as current. All new code and tests
  require build + actual infrastructure verification.
