# WionAgent Platform v2.3 development candidate

See the [v2.3 execution and declarative tasks guide](docs/V2.3.md), the
[refactor validation report](docs/validation-v2.3/README.md) and the
[MCP and OpenIddict lifecycle guide](docs/V2.2.md).

Multi-tenant agent/workflow infrastructure · .NET 10 · MAF · Temporal ·
PostgreSQL · ASP.NET Core + Swagger · OpenIddict (new identity host).

The execution fleet consists of [Execution.Agent.Worker](src/ExecutionPlane/Workers/Execution.Agent.Worker/README.md),
[Execution.Task.Worker](src/ExecutionPlane/Workers/Execution.Task.Worker/README.md) and the independent
Durable Dispatch Worker. Existing Temporal queue and workflow identities are preserved.

- [v2.1 changes, rules, ERD, flows and how to test](docs/V2.1.md)
- [System manual and release overlays](docs/WIONAGENT.md)
- [Architecture](architecture.MD)
- [PostgreSQL migration](deploy/postgres/README.md)
- [Angular Control Plane Console](src/ControlPlane/ControlPlane.Web/README.md)

## Start locally after restore/build validation

Compose runs the platform migration job before bootstrap and host startup.
For an existing database, follow the
[PostgreSQL adoption runbook](deploy/postgres/README.md#adopting-a-retained-database).
The [validation report](docs/validation-persistence/README.md) records the
baseline, migrated-schema checks and deployment results.

Use .NET SDK 10.0 and Docker Compose v2. Existing local mock demo is preserved.

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore
dotnet test tests/WionAgent.Workflow.UnitTests --no-build --no-restore
dotnet test tests/WionAgent.Runtime.UnitTests --no-build --no-restore
bash tests/run-e2e.sh
docker compose up -d --build
docker compose ps -a
python3 examples/control-plane/demo.py
python3 examples/control-plane/multi_tenant_demo.py
python3 examples/control-plane/enterprise_governance_demo.py
```

Swagger http://localhost:8090/swagger/index.html; Temporal UI http://localhost:8233.
Use the existing explicit local demo token, not production credentials.

For OpenIddict and the protected ERP connector, see the
[development stack and smoke](docs/V2.2.md#deployment-and-examples).
The [declarative refund example](examples/declarative-refund/README.md) covers
HTTP lookup, rules and approvals through YAML and the Control Plane with zero
model calls, plus a protected MCP task alias.

No shared provider API key; organization admins own keys and model entitlements.
The existing platform catalog continues to own immutable model/rate-card metadata.
Project admins control MCP connections and read-only tools. Token exchange/OBO
is disabled.
