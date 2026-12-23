# Execution Plane

Execution runs the PostgreSQL outbox and published `dag-v5` plans through
three default deployables. Task Worker polls the workflow/control and task
execution queues. Agent Worker polls the agent queue. Durable Dispatch
delivers outbox commands and reconciles terminal runs.

## Run independently

From the repository root, start an isolated local project.

```bash
docker compose -p wion-execution-dev -f src/ExecutionPlane/compose.execution.plane.yaml up -d --build --wait
docker compose -p wion-execution-dev -f src/ExecutionPlane/compose.execution.plane.yaml ps
docker compose -p wion-execution-dev -f src/ExecutionPlane/compose.execution.plane.yaml down
```

Compose uses the shared PostgreSQL and Temporal definitions. The platform
migration and shared platform provisioning jobs run before the workers. Temporal
schema and namespace setup also complete before the workers start. The
Control and Identity APIs and consoles can stay stopped. The deployment job
provisions the local worker assignment and model grants. To run a business
workflow, supply an admitted run through the platform outbox. The test suite
below seeds one through the publisher and admission store. The
[refund demo](../../examples/declarative-refund/README.md) submits runs through
the Control API.

For an additional local stack, set `WION_TEMPORAL_PORT=0` to allocate a separate
loopback port. The workers use `temporal:7233` on the Compose network,
and their health checks use the internal `/readyz` endpoint on port 8081.
The Compose defaults are for local development. For a deployment, follow the
[Task Worker rollout guide](../../docs/V2.3.md#task-worker-rollout-and-rollback)
and configure scoped runtime connections and the assigned pool credentials.

## Test independently

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore
CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh
```

The runner executes the Runtime unit suite and starts a disposable PostgreSQL
database and Temporal namespace for the integration suite. The fixture runs
the default three binaries with scoped credentials and uses a synthetic HTTP/MCP
connector and mock model. To run selected integration cases, pass
`--filter FullyQualifiedName~TaskWorkerCutoverTests`.

The integration suite starts the split hosts to create pre-cutover histories,
replays them during fan-out and approval waits, and verifies cutover and rollback
on the same Temporal queues. It also exercises grant removal/restoration,
SIGTERM draining and queue saturation. [Recovery tests](tests/WionAgent.Execution.IntegrationTests/Scenarios/ParallelRecoveryTests.cs)

Apply the parallel activation migration before starting the updated hosts.
[Database rollout](../../deploy/postgres/README.md)

See [architecture](architecture.md) and the [Task Worker settings](Workers/Execution.Task.Worker/README.md).
