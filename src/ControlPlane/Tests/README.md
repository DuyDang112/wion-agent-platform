# Control Plane tests

| Area | Coverage |
|---|---|
| `WionAgent.ControlPlane.IntegrationTests/Definitions` | Drafts, catalog, YAML and task versions |
| `WionAgent.ControlPlane.IntegrationTests/Resources` | Model catalog, provider credentials, HTTP connections and MCP |
| `WionAgent.ControlPlane.IntegrationTests/Governance` | Directory, membership, service accounts, grants and budgets |
| `WionAgent.ControlPlane.IntegrationTests/Deployment` | Publication, exact pins, runtime reads, admission and outbox |
| `WionAgent.ControlPlane.IntegrationTests/Host` | Startup, routing, scoped authorization, health, provisioning and binary compatibility |
| `WionAgent.ControlPlane.Definitions.UnitTests/Drafts` | Draft domain rules |
| `WionAgent.ControlPlane.ArchitectureTests` | Assembly and project dependencies, DI boundaries, and C# conventions |
| `Browser` | Standalone Console and OIDC browser checks |

Keep test cases with the owning module. Name methods
`Method_Scenario_ExpectedResult`. Put module-specific fixtures in the owning
module's `Fixtures` folder and reusable host/database setup in `Infrastructure`.
The `Environment` trait identifies Compose, Testcontainers and in-process tests.

Run from the repository root after a locked restore and build.

```bash
dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.Definitions.UnitTests --no-build --no-restore
bash src/ControlPlane/Tests/run.sh
WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
  dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests \
  --no-build --no-restore --filter 'Environment=Testcontainers|Environment=InProcess'
bash tests/run-e2e.sh --browser
```

Set `WION_TEST_CONTROL_PREVIOUS_BINARY` to a saved host DLL with its adjacent
dependencies to include binary rollback verification. The fixture runs on its
own PostgreSQL database. Browser checks load Playwright from
[ControlPlane.Web](../../ControlPlane.Web/README.md).
