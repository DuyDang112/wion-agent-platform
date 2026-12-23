# Execution.Task.Worker

Task Worker uses `WION_TASK_TOKEN` to discover project assignments and bind
activity leases. A workflow/control poller serves `wionagent.workflow.v4`
and a task execution poller serves `wionagent.task.v1` for each assignment.
All task kinds execute through `wionagent.execute-task.v1`. The pinned
`TaskKind` selects the adapter.

| Variable | Default | Purpose |
| --- | --- | --- |
| `WION_TASK_QUEUES` | `all` | Use `execution` with the split Workflow Worker during a staged rollout or rollback |
| `WION_TASK_PROJECT_SLOTS` | 8 | Per-project task execution slots |
| `WION_WORKFLOW_PROJECT_SLOTS` | `WION_TASK_PROJECT_SLOTS` | Per-project workflow-task slots and per-project control-activity slots |
| `WION_TASK_EXECUTION_SLOTS` | 512 | Process-wide task execution slot budget |
| `WION_TASK_WORKFLOW_SLOTS` | 512 | Process-wide workflow-task slot budget |
| `WION_TASK_CONTROL_SLOTS` | 512 | Process-wide control-activity slot budget |

Each budget divided by its per-project slot count bounds the assigned projects
the host can serve. The combined host uses the smallest of the three bounds.
Database discovery caps a shard at 64 projects. Pollers reserve slots per
queue. The process shares a Temporal client and a PostgreSQL connection pool,
so size database and CPU capacity for the combined workload.

The `task` pool readiness and assignment gauges count each project once,
with all enabled pollers required. SIGTERM stops polling and gives in-flight
activities up to 30 seconds to finish before requesting cancellation.

Configure [HTTP and MCP policies](../../../../docs/V2.3.md#http-configuration) for
external tasks. Follow the
[Task Worker rollout and rollback](../../../../docs/V2.3.md#task-worker-rollout-and-rollback)
when replacing split hosts.
