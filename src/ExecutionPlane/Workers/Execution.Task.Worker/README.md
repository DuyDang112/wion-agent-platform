# Execution.Task.Worker

Runs the existing Temporal workflow interpreter, trusted business activities
and governed connectors. Each logical pool uses its own worker credential,
assignment discovery and queue. The process shares one database data source
and one Temporal client. Durable Dispatch runs independently.

| Variable | Default | Purpose |
| --- | --- | --- |
| `WION_TASK_POOLS` | `workflow,activity,tool` | Comma-separated logical pools enabled in this process |
| `WION_TASK_PROJECT_SLOTS` | 8 | Activity slots per assigned project per pool, and workflow-task slots per workflow project |
| `WION_TASK_WORKFLOW_SLOTS` | 512 | Maximum workflow-task slots per process |
| `WION_TASK_CONTROL_SLOTS` | 512 | Maximum workflow control-activity slots per process |
| `WION_TASK_ACTIVITY_SLOTS` | 512 | Maximum business activity slots per process |
| `WION_TASK_TOOL_SLOTS` | 512 | Maximum connector activity slots per process |

Each pool allocates fixed slots per project before polling. If capacity or shard
configuration cannot cover all discovered assignments, that pool stops polling and
reports unavailable. The database discovery limit remains 64 projects per pool
per shard. Size both slot limits and database connection capacity for each deployment.
The optional readiness probe requires all enabled pools to be healthy with active
assignments. Scrape metrics expose per-pool assignment counts and readiness under
the fixed labels `workflow`, `activity` and `tool`.

Set `WION_WORKFLOW_TOKEN`, `WION_ACTIVITY_TOKEN` and `WION_TOOL_TOKEN` only
for their enabled pools. A process can access the credentials for every pool it
hosts. To isolate mutation-enabled tools, deploy one Task Worker profile with
`WION_TASK_POOLS=workflow,activity` and another with `WION_TASK_POOLS=tool`.
The tool profile also requires explicit worker and project mutation opt-in for
approved mutations. See [HTTP and legacy module configuration](../../../../docs/V2.3.md#http-configuration).

For upgrade and rollback, stop admissions, drain active workflows, and stop all
prior execution workers before starting the replacement pollers. Keep the existing
database, Temporal namespace and shard configuration. See the
[v2.3 rollout and rollback procedure](../../../../docs/V2.3.md#upgrade-and-rollback).
