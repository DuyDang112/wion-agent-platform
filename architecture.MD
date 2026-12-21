# WionAgent architecture

- [v2.2 candidate architecture, MCP and identity ERD](docs/V2.2.md#architecture)
- [v2.1 architecture, package boundaries, ERDs and sequence diagrams](docs/V2.1.md)
- [v2.0 foundation system architecture and execution mechanics](docs/WIONAGENT.md#2-architecture-and-data-model)

The v2.3 candidate hosts the existing workflow, activity and tool pools in a
single Execution.Task.Worker application. Execution.Agent.Worker retains agent
execution and DurableDispatch.Worker independently delivers durable commands.
The [Task Worker deployment guide](src/ExecutionPlane/Workers/Execution.Task.Worker/README.md)
describes the pool credentials and resource limits.

## Declarative task dispatch

The immutable graph resolves a task alias to an existing activity route.
The Task Worker checks its lease and resolves the prepared artifact before
executing the pinned task. The journal independently verifies the output,
receipt where required, and live task grant before it advances the cursor.

```mermaid
sequenceDiagram
    participant C as Control Plane
    participant D as Durable Dispatch
    participant T as Temporal
    participant W as Task Worker
    participant P as PostgreSQL
    participant E as Approved connector

    C->>P: Publish scoped versions and manifest
    C->>P: Commit admission and start command
    D->>P: Claim outbox command
    D->>T: Start existing workflow type and ID
    T->>W: Existing pool and activity name
    W->>P: Bind attempt, prepare input and check task pin
    alt HTTP or registered MCP
        W->>P: Commit send-once claim
        W->>E: Invoke approved connector
        W->>P: Confirm receipt and encrypted output atomically
    else Pure task
        W->>W: Evaluate bounded typed input
        W->>P: Store encrypted step output
    end
    W->>P: Check live grant and commit step and cursor
    W-->>T: Return journaled result
```

## Project-owned task records

All five new execution tables use organization and project in their keys and
enforce row-level security. The existing published version holds the canonical
capability. The workflow manifest pins that capability and, through its
canonical definition, the bound HTTP operation and connection version. The
credential pointer on the HTTP connection root selects a version of that same
root. Registered MCP aliases use the existing MCP tables and tool grants.

```mermaid
erDiagram
    PROJECTS ||--o{ HTTP_CONNECTIONS : owns
    HTTP_CONNECTIONS ||--o{ HTTP_CONNECTION_VERSIONS : publishes
    HTTP_CONNECTION_VERSIONS ||--o{ HTTP_OPERATION_VERSIONS : contains
    HTTP_CONNECTION_VERSIONS |o--o| HTTP_CONNECTIONS : current_credential_version
    CONTROL_DRAFTS ||--o{ TASK_VERSIONS : produces
    PUBLISHED_VERSIONS ||--o| TASK_VERSIONS : contains_canonical_task
    HTTP_OPERATION_VERSIONS |o--o{ TASK_VERSIONS : binds_http_tasks
    TASK_VERSIONS ||--|| TASK_PERMISSIONS : controls
    RUNS ||--o{ TOOL_CALLS : tracks_receipts
```

An HTTP tool receipt records the input digest, invocation ID, capability,
dispatch attempt and request fingerprint. Existing receipts retain their
original representation. The [v2.3 guide](docs/V2.3.md) describes authoring,
configuration, the engine decision and rollout.

## PostgreSQL ownership

Control and Execution share the platform database. The shared PostgreSQL
assembly defines the canonical relational model and scopes connections from
verified host identities. Control retains bounded keyless query projections.
The execution stores and governance commands retain their transactional SQL
and locks for claims, ledger, publication and outbox handling.

The deployment-only [migration project](src/Persistence/Database.Migrations)
owns platform DDL, security objects and history. Both planes check the
supported history through their existing roles. Execution admission and
workers use PostgreSQL and Temporal without a running Control Plane API.
Identity maintains its own PostgreSQL database and EF history.
