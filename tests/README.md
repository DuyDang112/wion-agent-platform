# Dynamic workflow & execution tests

For v2.2, run the complete ERP and OpenIddict protocol smoke against the
[combined Compose stack](../docs/V2.2.md#deployment-and-examples). The
[validation report](../docs/validation-v2.2/README.md) tracks actual runs.

```text
tests/
  WionAgent.Workflow.UnitTests/
    Compiler/         Graph and schema invariants
    Serialization/    YAML, plan identity
    Fixtures/         Shared definitions
  WionAgent.Runtime.UnitTests/
    Security/         Provider credential crypto
    FinOps/           Immutable rate cards
    Operations/       Capacity gates and telemetry
  WionAgent.Execution.E2E.Tests/
    Infrastructure/   Isolated tenant, DB, process lifecycle, auth, polling
    Scenarios/        One class per operational concern
      Governance/     IAM, model, billing cycles, topology
  smoke/              Optional HTTP-only Compose demo
  run-e2e.sh          Isolated infra and xUnit entrypoint
```

Use Arrange/Act/Assert; assertions should describe a business invariant. Add graph rules to Workflow.UnitTests, pure runtime policy/crypto/limiter tests to Runtime.UnitTests, DB/Temporal/worker failure scenarios to E2E and reusable setup to Infrastructure. Avoid sleep-based success assertions; wait until the durable point of interest before inducing a failure. Do not add new external provider dependencies to tests; use the deterministic mock. Use fresh IDs every case, and keep destructive scenarios serialized. Fixture's E2E opt-in and isolated database are required.

Use a Release solution build and `CONFIGURATION=Release bash tests/run-e2e.sh`.
The runner provisions local roles, and the fixture starts the deployment
migrator for the dedicated test database. Temporal uses dedicated databases on
the same disposable PostgreSQL service. Use a fresh Compose project for the
full suite and set `WION_TEST_POSTGRES_PORT` and `WION_TEST_TEMPORAL_PORT` if
the default loopback ports are in use. Set `WION_TEST_INITIALIZE=false`
to verify an existing managed fixture. The synthetic connector uses a
separate temporary database for observable external effects. For manual
infrastructure, set `WION_TEST_E2E=true`, `WION_TEST_ADMIN_CONNECTION`,
`WION_TEST_CONNECTION`, `WION_TEST_TEMPORAL_ADDRESS` and optionally
`WION_TEST_TEMPORAL_NAMESPACE` after provisioning the disposable roles.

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

See [the platform migration runbook](../deploy/postgres/README.md) for the legacy and managed installation paths.

## v2.1 candidate checks (not run in export environment)

- New model/provider/MCP E2E scenarios in Scenarios/Governance.
- Run OpenIddict protocol integration via `python3 tests/smoke/test_openiddict.py`
  with the identity compose stack and optional real Control Plane URL; see
  [v2.1 guide](../docs/V2.1.md#6-identity-startup-and-oauth2-tests).
- Do not count historical v2.0 results as current. All new code and tests
  require build + actual infrastructure verification.
