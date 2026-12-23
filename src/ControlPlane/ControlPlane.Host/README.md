# ControlPlane.Host

The HTTP host composes the four [Control Plane modules](../architecture.md).
Each module exposes registration and endpoint mapping through its Features
project. Put use-case handlers, validation, request types and response types
with their slices under [Modules](../Modules).

| Host location | Responsibility |
|---|---|
| [Program.cs](Program.cs) | Build the host, install the pipeline, and map endpoints. |
| [Hosting](Hosting) | Register the four modules and group endpoints by API scope. |
| [Adapters](Adapters) | Connect verified HTTP identity and access checks to module contracts. |
| [Security](Security) | Authenticate requests, bind verified scope, and enforce host-level policy. |
| [Http](Http) | Map health, readiness and metrics. Translate operational exceptions. |
| [OpenApi](OpenApi) | Configure Swagger and preserve published schema IDs. |

Governance Infrastructure resolves live membership, verifies service accounts,
and checks project status. Shared PostgreSQL infrastructure owns the Control
database pool and the schema compatibility checks.

The [platform provisioning job](../../../deploy/Platform.Provisioning)
supplies the initial directory and worker metadata after migrations. The API
connects with the scoped Control and Runtime roles. See the
[system manual](../../../docs/WIONAGENT.md#9-api-reference) for the HTTP contract.

## HTTP contract

Project operations use `/v1/organizations/{org}/projects/{project}`. Use
`GET /model-entitlements` under that project path for model selection and
`PUT /v1/organizations/{org}/model-providers/{provider}` for provider credentials.

The OpenAPI document is served at `/swagger/v1/swagger.json` when enabled.
Schema IDs now use the namespaces of the owning module or Contracts project.
Regenerate any clients built from the prior Swagger document. The Compose
service is `control-plane-host`, and the entry point is
`WionAgent.ControlPlane.Host.dll`.

The [root Compose stack](../../../compose.yaml) serves both consoles. Use the
[Control-only](../compose.control.plane.yaml) and
[Execution-only](../../ExecutionPlane/compose.execution.plane.yaml) stacks
for independent development.
