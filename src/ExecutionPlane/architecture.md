# Execution Plane architecture

The [Execution Plane onboarding guide](onboarding.md) maps the runtime interfaces
and traces an admitted run from outbox dispatch through finalization.

Control Plane publishes immutable deployments and atomically commits the run,
input artifact and start command to the platform database. Durable Dispatch
claims commands using the dispatch credential, sends them through
`IWorkflowEngine`, then acknowledges the lease. The start command binds one
stable workflow identity. Operator approvals and cancellations go through
the same outbox. Temporal history drives scheduling, and PostgreSQL stores
the durable business state, artifacts, receipts and usage ledger.

| Process | Queue family or entry point | Pool |
| --- | --- | --- |
| Task Worker | `wionagent.workflow.v4` and `wionagent.task.v1` | `task` |
| Agent Worker | `wionagent.agent.v3` | `agent` |
| Durable Dispatch Worker | PostgreSQL outbox and Temporal client | `dispatch` |

Shared hosts discover projects from the assignments for their pool and
shard. Task Worker uses the live `task` grant to discover assignments once
per cycle. Both queue pollers share one Temporal client, database pool and
probe. The probe counts a project when both pollers are running. Exact
activity queue, activity ID, run and attempt bind the lease. Workflow-task,
control-activity and task-execution slots have independent limits.

`Runtime.Temporal` owns the deterministic interpreter and shared Temporal
hosting. Task Worker registers the interpreter alongside plan, graph, condition,
approval and finalization activities on the workflow queue. It registers one
activity on the task queue, which resolves the executor by immutable `TaskKind`.
`Runtime.Models` owns the metered `IModelGateway`, canonical model payload,
and local model capacity. The Agent Worker provides the scoped `IModelProvider`
and checks live provider credentials again after the model claim commits.
`Runtime.Tools` owns `IToolInvoker` and coordinates the keyed adapters for
governed tasks and read-only agent functions. `Runtime.Infrastructure`
implements the distinct model and tool stores and transactional authority.
With a committed send claim, a missing response goes to reconciliation.

## Source layout

| Project | Responsibilities by folder |
| --- | --- |
| `Runtime.Abstractions` | `Execution`, `Workflows`, `Tasks`, `Agents`, `Models`, `Tools`, and `Artifacts` hold contracts and data by their consumers. |
| `Runtime.Core` | `Execution` coordinates preparation, receipt replay, execution, and commit. `Graph` resolves switch routes. `Approvals` maps a recorded decision to a pinned branch. `Finalization` evaluates terminal readiness and constructs the run and step results. |
| `Runtime.Temporal` | `Workflows` holds the interpreter and its history-facing types. `Activities` binds activity scope. `Dispatch` owns the Temporal engine adapter. `Hosting` manages clients, pollers, and slots. |
| `Runtime.Tasks` | `Execution` selects the pinned executor. `Rules` evaluates deterministic tasks. `Connectors` runs governed tasks through `IToolInvoker`. `BusinessActivities` resolves the keyed Business SDK handler and verifies its pin and output. |
| `Runtime.MAF` | `Runtime` owns the agent invocation entry point. `Sessions` owns factory and invocation state. `Pipeline`, `Context`, and `Guardrails` assemble and validate the invocation. |
| `Runtime.Models` | `Gateway` coordinates metered calls. `Providers` holds the provider protocol and HTTP model adapters. `Pricing` checks the quote against the immutable published pins using `IPublishedExecutionReader`. `Capacity` manages local concurrency. |
| `Runtime.Tools` | `Gateway` coordinates tool calls. `Adapters` defines prepared transports. `Policies` checks the host mutation setting and exact approved edge and input. |
| `Runtime.Infrastructure` | `Authorization`, `Admission`, `Publication`, `Outbox`, `Execution`, `Artifacts`, `FinOps`, and `ToolCalls` contain the PostgreSQL adapters. Transactional graph, approval, and finalization code lives under `Execution`. `ToolCalls` owns receipt persistence, mutation authority, and HTTP/MCP connectors. `FinOps` holds model receipts and accounting. |
| `Workers` | Agent Worker binds activities and routes providers with live credentials. Task Worker binds control and task activities and registers its executors. Durable Dispatch delivers outbox commands. The split Workflow Worker links the same control activity source for rollback. |

Core uses runtime contracts and workflow definitions. Infrastructure implements
Core's two scoped step boundaries, with the existing SQL preparation and
journal transactions. Approval deadlines and conversation memory are written by
the PostgreSQL adapters. Temporal uses its existing registered workflow and
activity names, queue families, and wire payloads.
[ADR-02](../../docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR.md#adr-02--organize-by-responsibility-not-one-project-per-interface)

The [legacy source map](../../docs/refactoring/legacy-execution-plane/README.md)
links retired source snapshots to their current implementations.
