# WionAgent Platform v2.3 development candidate

See the [MCP and OpenIddict lifecycle guide](docs/V2.2.md) and
[v2.2 release validation](docs/validation-v2.2/README.md). The v2.1 guide
documents the preview baseline.

Multi-tenant agent/workflow infrastructure · .NET 10 · MAF · Temporal ·
PostgreSQL · ASP.NET Core + Swagger · OpenIddict (new identity host).

The execution fleet consists of [Execution.Agent.Worker](src/ExecutionPlane/Workers/Execution.Agent.Worker/README.md),
[Execution.Task.Worker](src/ExecutionPlane/Workers/Execution.Task.Worker/README.md) and the independent
Durable Dispatch Worker. Existing Temporal queue and workflow identities are preserved.
See the [refactor validation report](docs/validation-v2.3/README.md).

- [v2.1 changes, rules, ERD, flows and how to test](docs/V2.1.md)
- [Complete v2.0 baseline system manual, amended by v2.1](docs/WIONAGENT.md)
- [Architecture](architecture.MD)
- [PostgreSQL migration](deploy/postgres/README.md)
- [Angular Control Plane Console](src/ControlPlane/ControlPlane.Web/README.md)

## Start locally after restore/build validation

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

No shared provider API key; organization admins own keys and model entitlements.
The existing platform catalog continues to own immutable model/rate-card metadata.
Project admins control MCP connections and read-only tools. Token exchange/OBO
is disabled.
