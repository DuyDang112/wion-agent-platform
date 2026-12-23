# Production deployment starter

agent-worker.example.yaml is a **template**, not a one-command production
deployment. Use a private registry digest, precreated namespace/Secret and
approved certs, resources, service identity and NetworkPolicy. Repeat for each
shard. Deploy one Task Worker workload per shard with `WION_TASK_TOKEN` to
serve workflow/control and task execution. Keep the Agent Worker and
Durable Dispatch deployments separate. Restrict Task connector egress to
Task Worker. See the
[Task Worker settings](../../src/ExecutionPlane/Workers/Execution.Task.Worker/README.md). Configure API
separately behind HTTPS/OIDC ingress. Use separately provisioned Temporal persistence and
managed credentials for production.

The [rollout guide](../../docs/V2.3.md#task-worker-rollout-and-rollback) describes
the staged cutover and split-host rollback. Configure the HTTP origin and
token-route allowlists in the API and Task Worker and limit its
egress to operator-approved origins.

The Secret provides WION_CONNECTION (verified TLS), WION_AGENT_TOKEN,
WION_ARTIFACT_KEY_BASE64/ID, provider credential key/ID if needed,
TEMPORAL_ADDRESS/NAMESPACE and managed API key or mounted TLS cert paths.
Do not share database admin credentials with worker pods. No K8s API
permissions needed by the example worker. Keep probe/metrics port private.

The CPU HPA is a starting fallback, not the long-term scaler. Install a trusted
metrics adapter and scale same shard replicas on Temporal schedule-to-start/
task queue latency and backlog after capacity tests. Size global and per-project
model limits, Postgres max connections and provider quotas against replica
count. PDB/termination grace do not promise durability alone; the existing
Temporal retry, activity fences and billing reconciliation remain authoritative.

See [operations and production readiness](../../docs/WIONAGENT.md#12-operations-and-production-readiness). The YAML was syntax checked; no Kubernetes
cluster was available to apply or benchmark it.

Run the [platform migration Job](database-migrations.example.yaml) with the
reviewed migration image after role provisioning. Gate platform provisioning and all
platform workload rollouts on successful Job completion. For existing volumes,
run the explicit verify and adoption commands from the
[database runbook](../postgres/README.md) during the maintenance window. The
Secret holding the schema-owner connection belongs to that deployment step.
Worker and API probes read the platform history with their scoped roles.
