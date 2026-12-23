# Execution Worker Consolidation & Declarative Task Runtime

> Current rollout decision: use the current dag-v5 contract with one Task Worker credential and separate workflow-control and task-execution queues. Drain older queues before cutover and retain their histories for recovery and audit. Database.Migrations owns all schema changes. See the [current rollout](../V2.3.md#cutover-to-the-unified-task-route).

**Document type:** Implementation specification / Codex execution plan  
**Status:** Proposed; not an implemented or tested release  
**Audience:** Codex, Staff/Senior Software Engineers, maintainers  
**Scope:** Consolidate execution worker hosts, introduce declarative business tasks, retain execution guarantees  
**Language:** English for repository-ready implementation instructions; business intent and release boundaries below.

---

## 0. Mission and baseline

WionAgent is a multi-tenant AI execution and governance platform using .NET, Microsoft Agent Framework (MAF), Temporal, PostgreSQL, OpenIddict, and a vertical-slice Control Plane.

The objective is **not** to replace Temporal or rewrite the platform. Reduce deployment complexity and remove the requirement to compile a business module every time a project wants to call an approved business API or evaluate a deterministic rule.

Target outcome:

1. Exactly two **execution worker application types**: `Execution.Agent.Worker` and `Execution.Task.Worker`.
2. Keep `DurableDispatch.Worker` as an independent infrastructure delivery/projection host.
3. Preserve the existing dynamic workflow, worker identity, version pins, artifact, receipt, policy, approval, FinOps, provider and identity behavior.
4. Add a generic task runtime and project-scoped declarative task/connection authoring.
5. Demonstrate HTTP, MCP and deterministic rules through YAML/API without a new production C# business module.
6. Make orchestration boundaries cleaner so a future workflow engine can be added without replacing the task runtime.

### 0.1 Baseline and release gate

Use the **actual validated v2.2 checkout**, when available. The latest source examined for this specification is `WionAgent_Platform_v2.1-preview.zip` (v2.1 preview source, not a validated release). Historical v2.0 validation records 152 passing automated tests; this does NOT establish v2.1/v2.2 status.

If only the preview exists:
- Read its README, docs/V2.1.md and docs/validation/README.md.
- First complete the separate v2.2 MCP/OpenIddict work and establish a green baseline. Do not silently implement that missing scope in this refactor or label the preview as stable.
- Report missing .NET SDK, Docker/PostgreSQL/Temporal, package restore, or credentials explicitly. Do not export a validated release if required checks cannot run.
- The source paths/symbols in §2 are from the inspected v2.1 preview. Verify against the chosen baseline before edits; adapt names to real v2.2 changes rather than creating duplicate abstractions.

Read root `AGENTS.md` and any nested instructions, `README.md`, `architecture.MD`, `docs/WIONAGENT.md`, latest release notes, SQL migration README, worker host programs and existing tests.

### 0.2 In scope

| Requirement | Priority |
|---|---|
| Two execution worker applications; same durable command dispatcher | P0 |
| Logical workflow/tool/activity pools and independent slot budgets inside Task Worker | P0 |
| Shared engine-independent task contract and executor registration | P0 |
| Project-scoped trusted HTTP connections and immutable operation bindings | P0 |
| Declarative HTTP, registered MCP, bounded rule tasks | P0 |
| Task registry, permission, authoring/compiler, publication, Swagger | P0 |
| Deterministic decision tables, simple projection/validation | P1 within this refactor, after P0 is green |
| Read-only agent exposure through existing metered function path | P1; narrow compatible subset only |
| Legacy custom module compatibility and optional example | P0 |
| E2E, migration, replay, worker kill, duplicate dispatch tests | P0 |

### 0.3 Non-goals / deferred

- A second production workflow engine, replacing Temporal, generalized saga/loops, live engine migration, or rewriting Temporal history.
- Dynamic C# compilation, arbitrary scripts, plugin downloads, arbitrary URLs, SQL queries, unbounded expressions, user-controlled CLR type names.
- New identity provider, delegated token exchange/OBO, MCP transport/auth enhancements beyond the validated baseline.
- Autonomous multi-agent loops, richer memory, vector search, UI implementation.
- Full production hardening (HA/DR, KMS redesign, new distributed rate limiter, online shard migration, enterprise federation). Preserve existing controls and document separate backlog.
- Redesigning the database or adding services merely to demonstrate abstraction.

If v2.2 changes the implementation while preserving these invariants, prefer its established shared components. No unnecessary technology/package upgrades.

## 1. Architecture decisions

### ADR-R01 — Host consolidation without changing logical execution roles

There are two execution binaries, not two total processes or two SDK pollers. Production may run multiple replicas of either binary. Dispatcher remains independently deployable.

```mermaid
flowchart TB
    C[Control Plane: author / publish / admit] --> P[(PostgreSQL)]
    P --> D[DurableDispatch.Worker]
    D --> E[Temporal: durable orchestration]
    E --> A[Execution.Agent.Worker]
    E --> T[Execution.Task.Worker]
    subgraph TaskHost[Logical pools in Task Worker]
      W[workflow: interpreter / control activities]
      X[activity: deterministic / custom tasks]
      U[tool: governed HTTP / MCP]
    end
    T --> W
    T --> X
    T --> U
    A --> M[MAF / Model Gateway]
    A --> G[Approved read-only tool function]
    G --> U0[Shared governed external-call implementation]
    U --> U0
    M --> S[Model providers]
    U0 --> R[Business HTTP / MCP]
    W --> P
    X --> P
    U0 --> P
```

Agent calling a tool in this release uses the existing activity-local function path, NOT an unimplemented cross-worker nested Temporal call. Reuse the same external-call implementation; isolate grants, keep mutation disabled in Agent Worker.

### ADR-R02 — Generic task semantics, not a second orchestration framework

The pure task runtime receives an already-authorized execution request and pinned definition; it has no Temporal SDK dependency. Temporal remains responsible for scheduling, timeouts, durable approval waits, cancellation and delivering activity attempts.

- Rule/decision/transform tasks are pure, bounded computation; not LLM requests.
- HTTP/MCP operations are governed external actions; a generic task adapter must not create a second receipt/billing/send pipeline.
- Workflow control nodes (switch, map/join, parallel, approval, end, plan) remain control nodes, not arbitrary task definitions.

### ADR-R03 — Reuse canonical capability identities and storage

A task is a new authoring-facing capability, not another source of truth for published versions, step executions, or external claims.

Select one canonical compiler/pin strategy:
- Add a nullable typed task specification on the existing `CapabilityDefinition` model, omitted when null in canonical JSON.
- For a new HTTP task, normalized capability kind is `tool`. For pure rule/decision/transform/validation, kind is `activity`. Reserved handler keys are assigned by trusted compiler/catalog code, never by a project request.
- Authoring `type: task` is lowered into the exact existing compiled `tool` or `activity` node. For a registered MCP tool, reuse the existing exact registry capability; no duplicate wrapper with a new capability UUID.
- Keep legacy `tool`, `activity`, `agent` nodes and legacy publication semantics.
- New canonical definitions with TaskSpec use a new explicit compiler semantics version (proposed `dag-v3`). Readers accept old versions unchanged, reject unknown versions, verify digest and kind. Never reserialize or hash-upgrade published v1/v2 plans.
- If the actual v2.2 baseline already has a generic versioned capability, integrate with it rather than introducing a parallel TaskSpec scheme. Document the mapping in an ADR.

### ADR-R04 — No new arbitrary authority

Declarative requests describe a task, not its authority. A task can only access a version-pinned operation on a project-owned approved connection, within live permission and runtime policy. Neither workflow data nor model content controls URL host, auth headers, tenant, mutation permission, operation, handler type, credentials, or external request identity.

## 2. Source inventory and change map

The following paths are relative to repository root; verify against actual baseline.

| Existing location / symbol | Required action |
|---|---|
| src/ExecutionPlane/Workers/Agent.Worker | Rename host/project to Execution.Agent.Worker; preserve MAF and gateway composition |
| src/ExecutionPlane/Workers/Workflow.Worker | Move DynamicControlActivities and workflow registration into Task Worker; preserve DynamicWorkflow type and native approval Signal/Update attributes |
| src/ExecutionPlane/Workers/Activity.Worker | Move BusinessActivities and BusinessActivityExecutor; adapt to shared task runtime; keep trusted legacy handler path |
| src/ExecutionPlane/Workers/Tool.Worker | Move DynamicToolActivities and legacy tool registrations; delegate new tasks via existing governed invoker |
| src/ExecutionPlane/Workers/DurableDispatch.Worker | Retain host, routing, outbox semantics |
| Runtime.Temporal/SharedTemporalWorkers.cs | Extend host lifecycle to supervise multiple logical worker groups; do not start IHost per pool |
| Runtime.Temporal/ActivityScope.cs | Bind verified pool context from registered adapter; preserve trusted SDK metadata and exact activity lease |
| Runtime.Abstractions/Dynamic/DynamicExecution.cs | Preserve legacy activity/type/queue constants and Route behavior |
| Runtime.Infrastructure/DependencyInjection.cs | Decouple common DB registration from single host pool identity; explicit scoped logical-pool binding |
| Runtime.Infrastructure/Authorization/{ExecutionEnvironment,ExecutionHostIdentity,RunActivityAuthorizer}.cs | Verified pool/project binding, no broad task-pool token bypass |
| Runtime.Infrastructure/Dynamic/Execution/{DynamicNodeExecutor,DynamicStepPreparation,DynamicStepJournal}.cs | Preserve one prepare/execute/journal lifecycle; prove task success with existing artifacts/receipts |
| Runtime.Infrastructure/Dynamic/Publication/{CapabilityReader,DefinitionPublisher}.cs | Extend immutable canonical capability validation and dependency closure |
| Runtime.Infrastructure/Publication/PublishedCatalog.cs | Accept and validate new compiler version, verify task/operation pins; never weaken old validation |
| Runtime.Infrastructure/Tools/{Connectors,Persistence,Policy,Registry} | Extend approved HTTP operation route; reuse ToolCallStore, claim and reconciliation |
| Runtime.Abstractions/Contracts/{IToolInvoker,IWorkflowEngine,IRunActivityAuthorizer}.cs | Preserve existing interfaces; introduce ITaskRuntime; do not couple to Temporal types |
| Workflow.Definitions/Model/{CapabilityDefinition,WorkflowDefinition,CompiledWorkflowPlan}.cs | Add typed TaskSpec and authoring task alias; omit absent new props |
| Workflow.Compiler/Compilation/WorkflowCompiler.cs and Validation/{DefinitionRules,MutationValidation}.cs | Resolve/norm task before current graph/schema/mutation verification; extend parallel capability validation |
| Workflow.Serialization | Strict YAML parsing for tasks/connections/drafts, preserve old import behavior |
| ControlPlane.Api/Features/Authoring/{AuthoringContracts,AuthoringCompiler,PublishWorkflow}.cs | Add exact task pins, bounded registry reads, atomic publication, approved bind |
| ControlPlane.Api/Features/{McpRegistry,Drafts,Catalog,Governance} | Reuse registry/draft permissions; no duplicate catalog |
| modules/Business.OrderManagement | Preserve legacy demo compatibility; move optional demo composition out of required production path |
| SDK/Business.Sdk | Add declarative helpers, legacy trusted extension preserved |
| WionAgent.sln, Dockerfile, compose*.yaml, deploy/, examples/, tests/ | Update build targets, worker harness, readiness, deployment, examples and docs |

### 2.1 Compatibility watchlist

Existing `DynamicExecution` routing:

| Logical node/purpose | Activity identity | Pool | Queue base |
|---|---|---|---|
| agent | wionagent.execute-agent.v1 | agent | wionagent.agent.v3 |
| tool | wionagent.execute-tool.v1 | tool | wionagent.tool.v3 |
| activity | wionagent.execute-activity.v1 | activity | wionagent.activity.v2 |
| plan | wionagent.load-plan.v1 | workflow | wionagent.workflow.v3 |
| switch | wionagent.evaluate-condition.v1 | workflow | wionagent.workflow.v3 |
| parallel/join/map | wionagent.graph-control.v2 | workflow | wionagent.workflow.v3 |
| approval | wionagent.open-approval.v3 / wionagent.resolve-approval.v3 | workflow | wionagent.workflow.v3 |
| end | wionagent.finish-dynamic.v1 | workflow | wionagent.workflow.v3 |

Workflow type: `wionagent.dynamic-workflow.v2`. Stable activity ID: `node:{step}`; approval resolve suffix stays unchanged. Keep organization/project suffixes (including legacy default project exception). Keep stable workflow IDs, invocation IDs, action keys, model call slots, artifact IDs, outbox command IDs, mapped engine run IDs and attempt semantics. Pool names are logical grants; **do not rename them to task** for existing history.

## 3. Target structure and dependency rules

```text
src/
  BuildingBlocks/
  IdentityPlane/
    Identity.Api/
  ControlPlane/
    ControlPlane.Api/
      Features/
        TaskRegistry/
        Connections/
        Authoring/
        McpRegistry/
        ...
    ControlPlane.Bootstrap/
  Workflow/
    Workflow.Definitions/       # pure authoring DTOs and compiled graph
      Tasks/
    Workflow.Compiler/          # pure compiler and semantic validation
    Workflow.Serialization/     # strict YAML/JSON
  ExecutionPlane/
    Runtime.Abstractions/       # ITaskRuntime, refs and result contracts
    Runtime.Tasks/              # no MAF, Temporal or DB dependency
      Execution/
      Rules/
      DecisionTables/
      Transformation/
      Validation/
      External/
      Custom/
    Runtime.Infrastructure/     # DB/store, permission, credential, receipts, connectors
    Runtime.MAF/                # agent runtime and metered function path
    Runtime.Temporal/           # SDK adapter, orchestration, trusted activity context
    Workers/
      Execution.Agent.Worker/
      Execution.Task.Worker/
      DurableDispatch.Worker/
  SDK/
    Business.Sdk/
modules/
  Business.OrderManagement/     # optional, legacy/demo trusted module
examples/
  declarative-refund/
tests/
  WionAgent.Workflow.UnitTests/
    Tasks/
  WionAgent.Runtime.UnitTests/
    Tasks/
    WorkerHosting/
  WionAgent.Execution.E2E.Tests/
    Tasks/
    WorkerConsolidation/
    Migration/
```

- Do not move Runtime.Temporal to a different path solely for folder aesthetics. Engine-neutral core may be extracted later when a second adapter is justified.
- Workflow.Definitions -> no infrastructure. Compiler -> Definitions only. Serialization -> Definitions and parser.
- Runtime.Abstractions -> Definitions + BuildingBlocks. Runtime.Tasks -> Abstractions + pure Definitions. Inject connection/external invocation ports; never reference Runtime.Infrastructure or Temporalio/MAF from Runtime.Tasks.
- Runtime.Infrastructure implements ports; no reference to host applications. Control Plane remains vertical slice; only trusted composition roots reference concrete adapters.
- Workers wire DI and hosting. Keep business logic out of Program.cs. No cross-worker project references.
- Preserve concrete runtime host executables only for the new applications. Remove old csproj/solution/deploy targets after all references and compatibility coverage move.
- Keep files/classes focused by responsibility; do not enforce arbitrary line-count metrics, but split handlers by concern; avoid god services, generic CRUD/repository layers, or needless wrapper interfaces.

## 4. Implementation sequence (commit-sized phases)

**Work in order; each phase should build and pass its relevant tests before proceeding.** Keep separate commits and a short evidence log `docs/validation-v2.3/`.

| Phase | Deliverable | Stop / acceptance gate |
|---|---|---|
| 0 | Baseline audit, locked restore, build, tests, representative old history fixtures | Green validated baseline or explicit blocker |
| 1 | Host consolidation only, logical pools preserved | Old demos, kill/duplicate, approval signal/update and migration/replay tests pass |
| 2 | Task contracts, executor registry, deterministic lifecycle | Legacy task/tool results identical; pure evaluator unit tests |
| 3 | Immutable task/connection definitions, compiler and schema checks | Legacy digest snapshots unchanged; valid/invalid DAG/DSL cases |
| 4 | PostgreSQL migration, Control Plane vertical slices, registry authorization | Fresh and populated migration; API/RLS/CAS tests |
| 5 | Governed HTTP and MCP integration | Receipts, mutation and failure tests, no gateway bypass |
| 6 | Rules, decision tables, projection/validation, SDK | Deterministic golden cases, bounds and typed mapping |
| 7 | Declarative end-to-end demo, optional read-only agent exposure | No production business module dependency for new flow; mock and OAuth/MCP regression |
| 8 | Release verification, docs, package/deploy cleanup | Release gates §13 pass |

Some compile/test commits may contain small helper changes earlier than the phase where the feature becomes usable. New feature publication must be disabled until all required verification is complete.

### Phase 0 — Preflight

- Record exact baseline Git commit or archive SHA, SDK from global.json, lockfile state, package/DB versions.
- Run commands in §13; record actual output, failed tests, skips, environment limitations.
- Save representative manifest JSON bytes + digest, compiled-plan bytes + digest, workflow ID, queue names, action/receipt identities and sanitized real Temporal histories (no credentials/content).
- Include active workflow waiting at approval, completed workflow, failed/uncertain external action and pending ledger migration fixture.
- Fix baseline errors separately; no broad test edits to hide failures. Do not claim historical v2.0 test logs as fresh evidence.

## 5. Phase 1 — Worker consolidation implementation

### 5.1 Composition roots

Rename/migrate Agent.Worker to Execution.Agent.Worker. Keep its agent pool, model provider router, scoped MAF runtime and bounded function behavior.

Task Worker hosts these three logical pools concurrently:
- workflow: DynamicWorkflow + DynamicControlActivities
- activity: BusinessActivities (later generalized TaskActivities adapter)
- tool: DynamicToolActivities

One generic host lifecycle, one shared Temporal client per process/namespace, one shared NpgsqlDataSource per compatible DB role/connection configuration, not one per project. If separate roles require different pools, cap each explicitly; do not weaken DB permissions to force one connection.

Inspect current implementation before refactor: AddPostgreSqlExecutionStore registers one ExecutionHostIdentity and binds ExecutionEnvironment from ProjectScopeSelection; calling it three times with different pool strings will create ambiguous/last-wins DI behavior. **Do not do this.**

Target binder pattern (conceptual C#; match actual baseline names):

```csharp
public enum LogicalExecutionPool
{
    Workflow,
    Activity,
    Tool,
    Agent,
    Dispatch,
    Operator
}

public interface IExecutionAssignmentDiscovery
{
    Task<IReadOnlyList<ProjectScope>> DiscoverAsync(
        LogicalExecutionPool pool, CancellationToken ct);
}

// Implement this inside a trusted worker adapter / Infrastructure.
// Bind exactly once in a fresh activity DI scope after validating SDK metadata.
// Pool and project are NOT accepted from unauthenticated request bodies.
internal interface IExecutionScopeBinder
{
    void BindTrusted(ProjectScope project, LogicalExecutionPool pool);
}
```

- Separate AddCommonExecutionInfrastructure(...) from AddWorkerIdentityCatalog(...) and per-activity scoped identity selection.
- Trusted pool identity catalog loads existing WION_WORKFLOW_TOKEN, WION_ACTIVITY_TOKEN, WION_TOOL_TOKEN (Agent only WION_AGENT_TOKEN; dispatcher only dispatch identity). No arbitrary env fallback in prod.
- Logical pool supervisor discovers assignments independently using exact credentials and shard config. Key active pollers by (pool, project), not project alone.
- Activity adapter verifies namespace, WorkflowType, actual WorkflowId/RunId, ActivityId, ActivityType, queue and attempt before binder selects identity. Route must agree with admitted manifest and pool; existing RunActivityAuthorizer independently checks live DB grants and fence. A project granted only activity may not poll or bind tool.
- Honor per-pool topology mismatch as not-ready/fail closed; no silent truncation or cross-pool fallback.
- Existing dedicated demo profile remains supported; production shared discovery uses one fleet, no per-tenant process.

### 5.2 Worker supervision and resource isolation

Change SharedTemporalWorkers (or introduce small supervisor) to support multiple WorkerGroup registrations and one StartAsync/StopAsync pair. Reconcile additions/removals/restarts per group. Use one fresh activity scope per attempt. Dispose worker and cancellation token exactly once. Stop accepting new tasks on graceful shutdown, allow bounded active activity cleanup, keep receipt/accounting independent of caller cancellation.

Use separately bounded activity slots and workflow-task slots; enforce host-wide and per-project budgets **across per-project SDK worker objects**. Never multiply a nominal local cap by tenant count without accounting for it. Reserve workflow/control capacity; HTTP/MCP IO or CPU-heavy rules cannot starve approval/finalizer work. If one pool repeatedly fails, readiness reflects pool-level health and active assignments; no healthy aggregate masking dead pool. Keep fixed metric labels.

Suggested config (illustrative; translate into actual existing env/config names, validate consistency and reject invalid values):

```json
{
  "Execution": {
    "TaskWorker": {
      "EnabledPools": ["workflow", "activity", "tool"],
      "WorkflowTaskSlots": 8,
      "ControlActivitySlots": 8,
      "PureTaskSlots": 16,
      "ExternalTaskSlots": 8,
      "PerProjectTaskSlots": 4,
      "GracefulShutdownSeconds": 30
    }
  }
}
```

Do not promise these values as capacity targets. Preserve compiler/activity timeout and lease relationship: current 1–40s node bound, 2min schedule-to-close, 12s heartbeat timeout, 60s DB lease. No timeout increases in this refactor unless bounded recovery semantics and tests prove safe. Backpressure before dispatch claim; no unlimited wait in an SDK activity. Workflow tasks themselves do not do external I/O.

Security caveat: co-hosting multiple logical grants means one compromised process may access all its loaded grants. Concurrency limits are not a security sandbox. Provide opt-in deployment profiles of the same Task Worker binary (e.g., only workflow/activity or tool), and deploy mutation-enabled profiles separately when required. Default mutation opt-in remains false. Do not claim process-level isolation between co-hosted pools.

### 5.3 Compatibility rollout

- First deploy host consolidation with old activity registrations and names, no new task publications.
- Keep old DB role grants and template/topology pool identities. New host credentials are the union of configured logical pool grants, NOT a new all-access principal.
- Keep old version pollers available or drain according to actual worker versioning strategy. Exercise old history replay and an approval waiting during rollout; if unavailable, use documented coordinated offline drain, never advertise rolling compatibility without evidence.
- Update worker fixture/compose/Docker/Kubernetes/README/e2e bootstrap scripts, remove old binaries only after their registrations and tests are preserved.
- Multiple replicas of same configured pool should poll the same queue. Do not create new engine workflow IDs to recover a failed worker.

**Gate:** task host handles control/activity/tool legacy demos concurrently; independent pool grants validated; duplicate activity and worker death tests green; no queue/hash drift.

## 6. Phase 2 — Shared task contracts and runtime

Names below are target contracts, not code copied from an unimplemented SDK. Use existing Result<T>, ErrorKind, ArtifactReference, ExecutionScope and StepResult. Avoid DTO copies of established scope/receipt types.

```csharp
public enum TaskKind
{
    Http, Mcp, Rule, Decision, Transform, Validation, Custom
}

public sealed record TaskExecutionRequest(
    ExecutionScope Scope,
    Guid TaskVersionId,
    ArtifactReference Input);

public sealed record TaskExecutionResult(ArtifactReference Output);

public interface ITaskRuntime
{
    Task<Result<TaskExecutionResult>> ExecuteAsync(
        TaskExecutionRequest request, CancellationToken ct);
}

public sealed record PinnedTaskDefinition(
    Guid VersionId,
    string Digest,
    TaskKind Kind,
    CapabilityDefinition Capability);

public interface IPinnedTaskReader
{
    Task<Result<PinnedTaskDefinition>> GetAsync(
        ExecutionScope scope, Guid taskVersionId, CancellationToken ct);
}

internal interface ITaskExecutor
{
    TaskKind Kind { get; }

    Task<Result<TaskExecutionResult>> ExecuteAsync(
        PinnedTaskDefinition task, TaskExecutionRequest request,
        CancellationToken ct);
}
```

PinnedTaskDefinition may contain additional immutable operation binding/policy metadata; never contain plaintext credentials. Do not put digest or handler key in untrusted activity requests and treat it as authorization.

### 6.1 Runtime algorithm

1. ActivityScope binds trusted logical pool and lease as before.
2. DynamicNodeExecutor.PrepareAsync returns exact PreparedStep (verified run cursor, admitted input, pinned capability, attempt). Existing terminal result returns without execution.
3. Adapter calls ITaskRuntime with exact scope/version/input.
4. IPinnedTaskReader validates manifest digest, node kind/pin, valid scoped input reference and supported task spec; consult live task/connection/tool permissions.
5. Validate schema; dispatch by resolved immutable TaskKind via explicit registry. Reject duplicate or missing executor registrations at startup.
6. HTTP/MCP uses IToolInvoker and existing external claim/receipt contract. Pure executor reads scoped input, evaluates and validates deterministic output, persists exact StepOutput ID via IRunJsonArtifacts.
7. Bound result is converted to StepResult. Unknown remote outcome -> needs_reconciliation. Definitive failure -> failed. No result-success on invalid or missing receipt/artifact.
8. DynamicStepJournal independently checks scope, pin, accepted artifact, schema, receipt (for external action), then commits cursor/finalization under current fence and run lock. Never bypass journal. Preparation/journal called exactly once per attempt; do not implement new journal or duplicate artifact stores in ITaskRuntime.
9. Cancellation propagates except bounded receipt/accounting cleanup, as in baseline.

Avoid a service locator accepting handler keys from a definition body. Registry uses trusted implementation registration; use typed keyed DI only after explicit immutable pin validation. Runtime.Tasks should not use PostgreSQL directly.

### 6.2 Failure classification

| Failure | Outcome |
|---|---|
| Invalid DSL, schema, kind, unsupported operator | Validation / no dispatch / non-retryable |
| Bad scope, disabled connection/task, stale fence | Forbidden / no dispatch |
| Stable identity with different fingerprint/content | Conflict / never overwrite |
| Capacity or transient infrastructure before claim | Existing bounded retry/backpressure policy |
| Provider called, response invalid/lost or cancellation | Existing receipt outcome classification; preserve unknown outcome and reconciliation |
| Physical worker failure after pure evaluation | Same input/version produces identical bytes; replay or recompute safely |
| Claimed external action, lost ACK | No second send; reconcile even read-only under current policy |

Use existing error code conventions; add stable sanitized codes for task errors. Don't catch OperationCanceledException and relabel it as a schema failure. Keep no raw body, token, credential or user data in logs.

## 7. Phase 3 — Declarative task DSL and compiler

### 7.1 Authoring contract

Use same model for JSON API, YAML and SDK. The following new `apiVersion: wionagent.io/task/v1` is a proposed version to implement explicitly; existing workflow YAML stays `wionagent.io/v1`. Do not accept generic YAML objects or deserialize unknown polymorphic CLR types.

```csharp
// Authored task document, conceptual property names.
public sealed record TaskDefinition(
    string ApiVersion,
    string Name,
    int Version,
    TaskKind Kind,
    string InputSchema,
    string OutputSchema,
    TaskSpec Spec,
    AgentExposure? AgentExposure);

// A closed discriminated union/simple DTO with exactly ONE typed payload.
// For HTTP, pin connection ID + operation version ID/digest, request mapping.
// For Rule/Decision/Transform/Validation, store typed bounded AST/table/spec.
// MCP refers to existing registry tool version; custom is trusted registration only.
```

Canonical representation must be deterministic: stable enum encoding, ordinal keys, invariant numeric serialization, deterministic collection sorting only where order has no semantics. Reject duplicate YAML/JSON properties, unknown fields, aliases/excessive expansions, oversized input, invalid UTF-8, inactive/unrecognized apiVersion, extraneous typed payloads. Preserve semantic order of first-match decision rows. Retain existing raw canonical bytes/hashes for old definitions. New normalized capability.TaskSpec extension uses JsonIgnore(WhenWritingNull) and never alters legacy byte serialization.

Names use current ValidKey convention (1..64, lower-case identifier). Versions positive. Scope identity is route/server context, not task YAML. Authoring may refer to stable name@version; publication resolves exact ID+digest. No floating latest. Task-level execution limits bounded by approved operation/project/workflow caps.

MVP schema remains existing BoundedObjectSchema: flat closed objects, max 32 primitive fields, required/optional, string enums, integer/decimal/boolean/string; max JSON 16 KiB, depth <=16. No nested schema expansion, implicit coercion or external schema refs in this change. New fields/mappings are restricted to the same subset. Future richer schemas need a separate version and compatibility tests.

### 7.2 HTTP task example

```yaml
apiVersion: wionagent.io/task/v1
name: orders.lookup
version: 2
kind: http
inputSchema: '{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}'
outputSchema: '{"type":"object","required":["orderId","status","amount","daysSinceDelivery"],"properties":{"orderId":{"type":"string"},"status":{"type":"string"},"amount":{"type":"integer"},"daysSinceDelivery":{"type":"integer"}},"additionalProperties":false}'
spec:
  connectionRef: erp-orders@1
  operationRef: orders.read@1
  pathParameters:
    orderId: orderId
agentExposure:
  enabled: false
```

Here `pathParameters` maps approved parameter names to required top-level input fields. No endpoint, literal auth header, method, arbitrary request template or secret. ConnectionRef/operationRef are resolved and pinned at publish. Operation owns method, path, request/response contract and side-effect classification. Do not trust a task's self-declared readOnly flag.

### 7.3 Rule task example (actual MVP switch uses a string)

```yaml
apiVersion: wionagent.io/task/v1
name: orders.refund-eligibility
version: 1
kind: rule
inputSchema: '{"type":"object","required":["orderId","status","amount","daysSinceDelivery"],"properties":{"orderId":{"type":"string"},"status":{"type":"string"},"amount":{"type":"integer"},"daysSinceDelivery":{"type":"integer"}},"additionalProperties":false}'
outputSchema: '{"type":"object","required":["orderId","decision"],"properties":{"orderId":{"type":"string"},"decision":{"type":"string","enum":["eligible","ineligible"]}},"additionalProperties":false}'
spec:
  expression:
    all:
      - field: status
        operator: equals
        value: delivered
      - field: amount
        operator: lessThanOrEqual
        value: 5000000
      - field: amount
        operator: greaterThanOrEqual
        value: 0
      - field: daysSinceDelivery
        operator: lessThanOrEqual
        value: 30
      - field: daysSinceDelivery
        operator: greaterThanOrEqual
        value: 0
  copyFields:
    orderId: orderId
  onTrue:
    decision: eligible
  onFalse:
    decision: ineligible
```

Fictitious business rules for demo, not production refund policy. The rule is pure and returns an output artifact, not an approval/capability grant. Strictly validate union of copy fields and branch literals against output schema; forbid duplicate target fields and extra properties. All required output fields must be covered on every branch.

### 7.4 Workflow using tasks

Use existing flat WorkflowDefinition shape with type: task as an authoring alias. This example intentionally has zero model calls and uses the existing switch string field semantics.

```yaml
apiVersion: wionagent.io/v1
name: declarative-refund-check
version: 1
entrypoint: lookup
inputSchema: '{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}'
maxModelCalls: 0
maxCostUsd: 0
nodes:
  - id: lookup
    type: task
    uses: orders.lookup@2
    inputFrom: input
    timeoutSeconds: 20
    maxAttempts: 3
    next: eligible-check
  - id: eligible-check
    type: task
    uses: orders.refund-eligibility@1
    inputFrom: lookup
    next: route
  - id: route
    type: switch
    inputFrom: eligible-check
    field: decision
    cases:
      - value: eligible
        target: review
    default: rejected
  - id: review
    type: approval
    inputFrom: eligible-check
    approvalTimeoutSeconds: 120
    cases:
      - value: approve
        target: approved
      - value: reject
        target: rejected
    default: expired
  - id: approved
    type: end
    inputFrom: eligible-check
    outcome: approved
  - id: rejected
    type: end
    inputFrom: eligible-check
    outcome: rejected
  - id: expired
    type: end
    inputFrom: eligible-check
    outcome: expired
```

This demo does not issue actual refunds. Add a separate protected synthetic mutation scenario only after explicit gate/receipt tests in §9. Existing mock-model entitlement may still be required by legacy manifest metadata even for zero-call workflows; use the existing entitled mock fixture in demo, document this limitation, make no model requests or reservations. Model-free manifest redesign is a separate ADR, not a reason to fake entitlement or loosen admission.

### 7.5 Compiler changes

Algorithm:
1. Validate authored task envelope, operation bindings, input/output schemas, permissions and limits.
2. Resolve uses reference from exact project catalog/drafts/immutable published version. Task kind HTTP/MCP -> effective tool; rule/decision/transform/validation -> effective activity; custom only trusted pre-registered descriptor. Existing MCP entry resolves to its canonical tool capability and exact digest.
3. Normalize before the existing DefinitionRules.ValidateNode / graph compiler. Specifically, task alias must not bypass MutationValidation, AgentProfileValidation, ParallelValidation, schema binding or dominators. Reject unresolved/mismatched references; distinguish authoring task from ordinary legacy activity.
4. Run current compiler acyclic/reachability/input dominance/schema compatibility, max nodes=32, max model calls=8 and approval constraints.
5. Require explicit approve edge + identical approved input for every mutation; never parallel or agent-exposed. Preserve rejection/timeout paths. HTTP operation classification governs effective ReadOnly.
6. Create immutable deployment manifest with exact task and connection operation pins, content digests and interpreter semantics. New version required for changed operation route/schema or task definition. Existing compiler versions/digests unchanged. Verify dependency closure includes all used tasks (no mutable lookup during replay).
7. Runtime published catalog verifies task kind+spec+operation/connection pin and rejects unsupported/unknown semantics. DAG stores routing and version IDs, not credentials or HTTP endpoints in Temporal history.

If introducing additional manifest properties, omit absent properties and record golden byte/hash tests. Do not use a single generic JSON document that could hide unknown fields/capabilities.

## 8. Phase 4 — Registry, connection data model, API

Logical model; adapt to current SQL tables rather than blindly creating all boxes.

```mermaid
erDiagram
    PROJECT ||--o{ TASK_DEFINITION : owns
    TASK_DEFINITION ||--o{ PUBLISHED_VERSION : publishes
    PROJECT ||--o{ SERVICE_CONNECTION : owns
    SERVICE_CONNECTION ||--o{ OPERATION_VERSION : versions
    OPERATION_VERSION ||--o{ PUBLISHED_VERSION : binds
    PROJECT ||--o{ TASK_PERMISSION : governs
    PUBLISHED_VERSION ||--o{ TASK_PERMISSION : grants
    DEPLOYMENT ||--o{ STEP_EXECUTION : pins
    PUBLISHED_VERSION ||--o{ STEP_EXECUTION : executes
    STEP_EXECUTION ||--o| TOOL_CALL : records
```

Recommended physical design:
- Reuse control.drafts and immutable execution.published_versions / definition_keys for version/content, existing step_executions for invocations, tool_calls/reconciliation for external action receipts. If a new canonical table is necessary, articulate ownership and constraints first.
- Add project-scoped HTTP service_connections with stable UUID, logical name, enabled, CAS revision, credential reference/version (encrypted secret in baseline vault), immutable endpoint/auth-policy version reference.
- Add published operation versions (ID, connection ID, exact version, digest, method, relative path template, allowed path/query/body parameters, request/response schemas, mutation classification, timeout bound, downstream idempotency profile). Immutable bytes. No changes via generic UPDATE of published content.
- Add project task entitlement/permission for exact task version (enabled, CAS revision, audit); reuse existing MCP tool permission and registry for MCP. In these tables all FK keys include org/project; non-tenant-safe global ID-only joins are forbidden. Avoid redundant two live-grant sources for same authority.
- Live operational enable/credential rotation independent from published version semantics. Connection root, method, path, approved issuer/audience/scopes or classification change requires new version. Secret rotation may change credential revision without changing semantics; revoked/missing credential denies, no fallback.
- Normalize references: task pins connection/operation version identity and digest; connection enabled state live. DB foreign keys, uniqueness and relevant composite indexes. Preserve RLS ENABLE + FORCE, scoped policies, least privileges, audit. No one-time bootstrap defaults in production.
- Add numbered **additive** migration next after actual v2.2 SQL sequence. For v2.1 inspection last script was 005-provider-connections.sql; do not hardcode 006 if v2.2 added one. Update fresh bootstrap and upgrade manifest. Never edit historical scripts in place for already deployed databases. Preserve manifests, usage holds, outbox and old tool receipts.
- Offline drain/upgrade is acceptable at this release if explicitly documented. If rolling supported, prove old/new reads; feature gate new publication until all compatible task pool replicas ready. No destructive downgrade on live executions.

### Control Plane vertical slices

Extend actual API conventions; candidate route prefix P = /v1/organizations/{org}/projects/{project}.

| Method + route | Purpose / authorization |
|---|---|
| GET P/tasks | Bounded paginated metadata/version browse; read permission |
| POST P/tasks/validate | Pure + scoped dependency validation; editor |
| POST P/tasks/drafts | Create/update exact draft revision with audit; editor |
| POST P/tasks/{id}/publish | Explicit pinned draft revision; publisher |
| GET P/tasks/{id}/versions | Exact immutable metadata/digests; read |
| PUT P/tasks/versions/{versionId}/permission | Enable/revoke with expectedRevision; project admin |
| GET/POST P/connections | Browse/register approved project HTTP connection; admin writes |
| PUT P/connections/{id}/credential | Rotate encrypted credential with CAS; admin |
| PUT P/connections/{id}/state | Revoke/enable via CAS; admin |
| POST P/connections/{id}/operations/publish | Pin operation route/schema/classification; privileged publisher/admin |
| Existing MCP routes | Reuse actual registry / OAuth / permission endpoints |
| Existing workflow validate/publish/import | Add TaskDrafts/exact task pins; preserve existing JSON fields |

Actual route design should follow v2.2 naming; publish means immutable commit, not arbitrary remote network call. Validate/edit/publish/operate custom grants do not confer organization, secret or membership administration. Agent/service account cannot authorize itself or manage credentials. Explicit live authorization on every API, no scope from headers/body. Use EF no-tracking bounded reads; SQL atomic commands/CAS, transaction locks and audit. Use existing Result pattern and HTTP error mapping. Return secret-free metadata; never expose encrypted blob/auth token/token endpoint credential.

At publication load only referenced task versions and bounded dependency closure, not full project catalog. Resolve exact draft IDs and expected revisions under transaction with established lock order. Lock project policy before run/connection claim where applicable; define consistent dictionary ordering for multi-row dependency guards. Recheck live permissions during admission and before new claims; denial never reactivates a revoked grant. Do not lock across external RPC.

## 9. Phase 5 — Governed HTTP and MCP executors

### 9.1 Connection registration (operator approved)

Example configuration (administration API / operator definition; not a workflow task payload):

```yaml
apiVersion: wionagent.io/connection/v1
name: erp-orders
version: 1
kind: http
origin: https://erp.internal.example
authentication:
  type: oauth2-client-credentials
  credentialRef: erp-service-account
  audience: https://erp.internal.example
  scopes:
    - orders.read
operations:
  - name: orders.read
    version: 1
    method: GET
    pathTemplate: /api/orders/{orderId}
    requiredPathParameters:
      - orderId
    readOnly: true
    timeoutSeconds: 10
```

Operation publication also pins input/output schema (same closed primitive schemas as HTTP task above or approved compatible schema); API must require them; omitted here only for readability. Project registration is subject to trusted operator origin/token issuer allowlist and egress network policies. No arbitrary corporate internal host from a tenant string. Local loopback exception strictly demo-only. Do not trust DNS names as sole network isolation.

### 9.2 HTTP binding and execution rules

- HTTP executor resolves pinned operation and connection server-side. Use bounded typed input mapping only: approved required primitive fields, URL encode path segment, allowlisted query names and JSON body field copy. No arbitrary string templates, header injection, dynamic schemes, host change or query construction from raw URL. Reject slash/backslash, dot segments, controls, ambiguous percent encoding and invalid parameter forms; enforce canonical origin after URI construction. No redirect following; no ambient cookie/proxy or tenant-supplied Authorization header. Require verified TLS outside explicit local demo.
- Keep HttpClient pooled; set auth per request. Limits for input/output, response stream, content type, status, headers, connect/read/operation deadline; parse strict JSON. Enforce schemas and immutable operation time bounds. Never expose remote exception/body beyond safe error code. Existing ConnectorTransport may currently be POST/closed route only: extend with reviewed typed method/route support instead of a second HTTP stack.
- Method alone is not safety. Mutation classification comes from trusted approved operation descriptor; default deny unknown effects. GET treated read-only only when operation explicitly approved. HTTP mutations disabled absent exact downstream idempotency contract and live project/worker policy. No implicit retry after committed dispatch permit.
- IToolInvoker implementation uses same pinned capability, ToolCallStore claim, stable ActionKey, request fingerprint and ToolResult. Incorporate operation version/digest, canonical request and input ref in proof. Reuse receipt replay for same identity and input; reject changed fingerprint. No network request inside SQL transaction.
- Before send: live task grant, operation enabled/connection enabled, active worker fence, approved exact mutation gate/input, scoped credential, capacity. Coordinate grant revocation with fresh claim transaction; recheck before RPC. In-flight remote effect cannot be undone by revoke.
- On confirmed successful response, atomically persist validated encrypted output and existing confirmation receipt. Existing DynamicStepJournal validates stable StepOutput and receipt handler/version/input digest independently. Post-claim timeout/malformed/unknown persists uncertain outcome; no blind resend even when read-only by default. Preserve original run/accounting state. If downstream supports durable idempotency, the key is still required; enabling automatic retries is a separate reviewed policy change, NOT part of this conservative release.
- Never create a second claim table for tasks. No special bypass modeled after legacy local demo tool exception. New external tasks require a confirmed receipt.

### 9.3 MCP

Reuse v2.2 validated MCP server/connection/tool registry, OAuth/token broker and IToolInvoker. Task Registry surfaces authorized MCP versions under their canonical references. A task node `type: task` with `uses: <registered-mcp-capability>@<version>` lowers to the existing tool kind and exact capability ID/digest. Do not wrap a registered MCP capability in a new ID: current resolver joins by capability_version and journal validates exact receipt identity. Do not add independent MCP connection or credentials tables.

MCP dynamic task read-only only for this slice, as baseline registry policy permits; no changes to unsupported OBO or transport semantics. Deny disabled capability, connection, missing permissions, auth audience/resource/tenant mismatch, expired/revoked grant. Tool output cannot grant permissions or choose next capability outside pinned graph.

### 9.4 Mutation test and demo

Supply a synthetic protected business endpoint with durable idempotency (DB-backed, not only an in-memory dictionary) scoped to tenant/action key. Only an approved operation marked mutation, direct exclusive approve edge, exact input and trusted Task Worker mutation profile may execute. Rejected, expired, skipped, canceled, mismatched input or agent-origin mutation must produce zero downstream sends.

Prove duplicate delivery, worker kill after remote effect and lost receipt do not duplicate effect; preserve unknown state for operator reconciliation. Do not claim a local permit guarantees remote exactly-once.

## 10. Phase 6 — Bounded deterministic evaluator

Design a pure interpreter over a typed AST. No runtime compilation or external dependencies required for MVP. Prefer a small testable expression parser/compiler over broad scripting libraries. If a library is used later, whitelist only the supported semantics and pin its version; never use arbitrary expression text as CLR code.

### 10.1 Semantics v1

| Feature | Rule |
|---|---|
| Nodes | all, any, not, predicate; exactly one discriminator per node |
| Predicates | required flat field + typed operator + literal; exists/isNull only if schema allows semantics; MVP may omit isNull because schema disallows null |
| Comparison | equals, notEquals for same primitive type; ordinal strings; integer/decimal compare with no implicit string coercion |
| Numeric | greaterThan, greaterThanOrEqual, lessThan, lessThanOrEqual; use checked Int64/decimal, reject overflow/invalid literal |
| Boolean | deterministic short-circuit in authored order; no side effects |
| Optional/missing | comparisons on missing field fail validation/declarative compile; require referenced fields or explicit exists predicate; invalid input is error not false |
| Strings | optional startsWith/endsWith ordinal; no regex in MVP |
| Output | copy required allowed primitive fields + typed literals, exact output schema; deny duplicate/missing fields |
| Bounds | proposed AST depth <=8, <=64 predicates/operators, <=32 fields, decision table <=32 rows, <=16KiB canonical payload; enforce compile and run |
| Determinism | invariant culture, no DateTime.Now, Random, network, DB, reflection, side-effect functions |
| Failure | typed Validation result; cancellation checked; no silently default allow or fallback to AI |

Use rule semantics version (e.g. rule-v1) in immutable capability pin. Changing evaluation semantics requires a new version and compatibility tests. Preserve order where evaluation/selection semantics matter. Top-level input only, no general JSONPath or path expressions. If time is required, make it a trusted explicit admitted input, not a current clock inside evaluator.

Implementation components (names adaptable):
```text
Rules/
  RuleDefinition.cs
  RuleExpressionValidator.cs
  RuleExpressionEvaluator.cs
  RuleTaskExecutor.cs
  RuleOutputBuilder.cs
DecisionTables/
  DecisionTableValidator.cs
  DecisionTableEvaluator.cs
Transformation/
  FieldProjectionExecutor.cs
Validation/
  SchemaValidationTaskExecutor.cs
```

Evaluator operates on bounded JsonElement/typed values, returns a small typed outcome, no DB. Executor reads exact artifact, validates input, calls pure evaluator and persists output. Cache only immutable verified parsed AST by scoped version+digest with bounded eviction; never cache live grant decisions. Avoid parsing schema/AST repeatedly when safe; do not compromise authorization rechecks. No model calls or usage ledger entries for pure tasks.

### 10.2 Decision / transform / validation P1

- Decision tables: explicit FIRST hit policy, ordered rows, each row a rule expression and output fields; require explicit default result or declared failure. No ambiguous policy interpretation. Validate all row/default outputs against schema and expose matched row index/ID as non-sensitive audit metadata where appropriate.
- Transform: flat projection of required primitive fields and literal constants. Reuse existing graph mapping semantics where possible rather than duplicating complex JSON transformation.
- Validation task: explicit input schema and result schema; return valid result only for authorized bounded input, otherwise typed validation failure. Do not turn schema failure into unauthorized acceptance.
- Custom: keep existing trusted IRegisteredBusinessActivity + HandlerKey exact hash check; custom handlers are operator-installed C# extension points, not tenant-authored arbitrary code. Require no network/mutation in a handler classified pure; external side effects must go through approved external invoker. Keep business-specific transactional logic in ERP/service.
- Defer arbitrary arithmetic expressions, loops, regex, arrays/nested schema, DMN/CEL runtime integration until actual use case and separate backwards-compatible semantic version.

## 11. Phase 7 — Agent exposure and example integration

### 11.1 Tasks as tools

Default all new tasks to non-exposed. A capability may be exposed to an agent only via explicit trusted read-only exposure, project grant, exact version and agent publication pin. Exposure alone is not permission.

Retain current MAF model slots, canonical model payload, admitted input and function intent receipt. Preserve max one opt-in read-only function and existing two model slots; no native vendor hidden retries or agent-selected arbitrary args. Extend read-only HTTP task exposure only if existing function binding/compiler/policy and exact receipt checks support it end-to-end. MCP existing exposure remains compatible. Pure task-as-function generalization is deferred if it would change receipt semantics.

No agent-to-worker cross-queue RPC in this refactor. The existing activity-local function invokes the shared governed external boundary with agent-specific scope and permission. Agent Worker registers only read-only allowed implementations and must not load mutation capabilities. Future cross-worker delegation needs its own durable invocation semantics, cost and cancellation design.

If new agent exposure cannot be fully validated, gate it off with an explicit unsupported response and keep prior function demo. This must be disclosed in release notes; never expose an unverified mutation.

### 11.2 Minimal end-to-end demo

Add examples/declarative-refund:
- README: expected services, ports, local synthetic authentication, reset instructions only for disposable environment.
- Connection + approved operation config, task YAMLs, workflow YAML from §7, API payloads or import script (not production management CLI).
- API script uses existing Swagger/Control Plane: create org/project, register approved HTTP service connection, bind credential, publish operation, validate/publish tasks, grant exact task versions, publish workflow, admit with idempotency key, inspect steps and approve/reject. Demonstrate eligible/ineligible route and timeout.
- Use synthetic connector, no real order/refund operation. Show no LLM request or model usage for task-only flow. Preserve existing mock/real model switch and all four adapter configurations from baseline.
- Add MCP task variant using authenticated internal sample and baseline OAuth integration. No vendor secret required for automated mock demo. Real GitHub/Figma/provider tests remain explicitly opt-in.
- Prove new declarative path works when trusted Business.OrderManagement module is not registered. Preserve old demo and old active deployments via explicit sample compatibility profile/optional module registration on deployment. Module still compiled for legacy tests/example if needed; do not force a separate production custom handler for declarative tasks.

## 12. Runtime independence boundaries

Keep Temporal default. Do not implement Runtime.Local or another durable engine in this task. Existing IWorkflowEngine remains engine client abstraction, and TaskRuntime/step executor contracts must not import Temporal SDK types. Control/DB authorization may retain Temporal-specific binding verification until a separately tested engine-neutral adapter migration. Separate trusted context adaptation from execution; do not add redundant wrappers just to hide a type.

Future work: EngineExecutionReference (engine key + instance/execution ID), capabilities at publication/admission, engine conformance tests; pin engine per run, never fallback mid-run due lost start ACK. State mapping must not rewrite old temporal_run_id or histories. Write ADR explaining why postponed.

## 13. Testing, verification and release acceptance

### 13.1 Mandatory matrix

| ID | Suite | Expected assertion |
|---|---|---|
| W01 | Worker topology | Two execution application types register all expected logical pools; no removed SDK activity names |
| W02 | Worker scope | Wrong pool, foreign org/project, mismatched task queue/namespace/attempt rejected |
| W03 | Concurrent scopes | No DI scope, environment credential or DB session leakage across tasks/tenant/pool |
| W04 | Failure | Kill one Task Worker replica during step; appropriate retry/replay, old workflow continues |
| W05 | Failure | Kill Agent Worker before/after claim; no duplicate send, holds preserved |
| W06 | Approval | Native Signals/Updates, duplicate/late approvals, reject/timeout/cancel preserved across rollout |
| W07 | Capacity | Saturated HTTP/pure pools cannot starve control activity; verify bounded host resources |
| W08 | Config | Missing token, shard mismatch, revoked assignment fail closed/readiness reflects pool failure |
| W09 | Shutdown | Stop pollers and cleanup once, no leaked lease/slot; unknown receipts preserved |
| C01 | Compiler | Legacy manifest and capability bytes/digests identical; old histories replay |
| C02 | Compiler | Task alias lowers to right route; unsupported/mismatched task/operation fails |
| C03 | Compiler | Invalid schema, references, cycle, branch lineage, model/cost bound or mutation edge fails |
| C04 | Parser | Duplicate/unknown fields, YAML expansion, oversized input, bad type/operator, invalid refs rejected |
| C05 | Publication | Exact version/digest/draft revision, CAS, concurrent publication; stale/floating reference rejected |
| A01 | API/IAM | Cross-org/project list, read, register, publish, runtime denies; secret management admin only |
| A02 | API/IAM | Revoked task/connection/permission/worker before dispatch blocks new external send |
| A03 | Secret | Token/key rotation, invalid credential fail closed, no plaintext logs/history/response |
| H01 | HTTP | Request path mapping and encoding, fixed approved host/method, output schema |
| H02 | HTTP security | Reject unapproved host, redirect, malicious path/query/header, SSRF/invalid TLS config |
| H03 | External receipt | Duplicate attempt same fingerprint reuses; conflict on changed input; same ActionKey |
| H04 | Crash | Claim commit lost ACK / process die after remote effect: no second dispatch, unknown outcome |
| H05 | External failure | Timeout, invalid body/content type/size, cancellation; known/pending receipt classified |
| H06 | Mutation | Gate approval exact input, approved operation, worker opt-in; reject/timeout/agent cannot send |
| H07 | MCP OAuth | Internal protected MCP via v2.2 sample; permission, wrong audience/project, revocation/expiry denied |
| R01 | Rules | Golden cases, exact numeric boundaries, type errors, negative values, ordinal comparisons |
| R02 | Rules | Culture independence, deterministic output bytes, missing field/overflow/depth bounds |
| R03 | Rules | Same input/version retry produces same artifact/result; invalid DSL denied and zero model calls |
| R04 | Decision/transform | FIRST match/default, mapped output exact schema, missing/extra fields rejected |
| R05 | Custom | Trusted legacy registered descriptor pin verified; no arbitrary handler injection |
| M01 | Migration | Fresh schema and populated upgrade; old pins, receipts, holds, outbox and permissions intact |
| M02 | Migration | DB RLS, grants, no unsafe cross-tenant FKs/session pooling |
| D01 | Demo | YAML/API HTTP + rule + approval flow works without new Business module or inference |
| D02 | Demo | Existing dynamic refund, parallel, agent, tool, org model, MCP, identity demos preserved |
| D03 | Agent | Existing read-only function/slot accounting; if new exposure enabled, exact pinned task and receipt proof |

Partition tests by feature and risk. Keep real database and engine E2E, not only mocks. Use deterministic fake HTTP transport for unit tests plus real synthetic HTTP/MCP service for E2E. Fault injection at actual claim/store/send/ACK boundaries, not merely exceptions before the interesting transaction. For each failure assert durable state, provider receive count, artifact reference, receipt and (where applicable) budget conservation.

### 13.2 Commands (adapt paths to real repo)

```bash
dotnet --info
docker info
docker compose version
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore
dotnet test tests/WionAgent.Workflow.UnitTests -c Release --no-build --no-restore
dotnet test tests/WionAgent.Runtime.UnitTests -c Release --no-build --no-restore
# existing run-e2e.sh must use the same configuration as built assemblies;
# update it to accept CONFIGURATION=Release or use the appropriate build.
CONFIGURATION=Release bash tests/run-e2e.sh

# Run existing validated baseline OpenIddict and MCP smoke against local demo
# according to actual v2.2 docs. Do not skip identity resource-server checks.
docker compose config
docker compose up -d --build --wait
docker compose ps -a
python3 examples/control-plane/demo.py
python3 examples/control-plane/multi_tenant_demo.py
# run actual existing governance/MCP/identity demos plus new declarative demo
```

Inspect current test runner: preview tests/run-e2e.sh uses dotnet test --no-build without -c. Make config consistent, not green by accidentally running old Debug assemblies. If new package is genuinely needed, restore in explicitly unlocked mode once to generate/review and commit lockfile; confirm end-to-end locked restore, no floating version.

Run isolated migrations (fresh plus populated previous release). Verify actual replay compatibility using existing Temporal SDK test facilities and sanitized exported histories. If composition uses Docker builds, run the actual built containers; YAML syntax check alone is not deployment validation. Publish all distinct executable hosts with Release. Check readiness for both execution worker types, per-pool status, dispatcher and identity. Record artifact/image version.

### 13.3 Release evidence

Required report docs/validation-v2.3/README.md:
- Baseline ID and new commit/hash, environment/SDK/DB/Temporal versions.
- Locked restore/build outputs (zero errors), prior/new test counts and failures/skips.
- Worker tree before/after, host registrations and compatibility evidence.
- Fresh DB and populated migration verification; preserved hashes/ledger/receipts.
- OAuth/MCP demo and declarative flow result with downstream receive counts.
- Fault tests, non-sensitive logs, measured execution constraints. No fabricated throughput or test results.
- List out-of-scope items, known limitations, required production gates not validated (HA/DR, true provider load, security audit, distributed quota, etc.).

No version release ZIP advertised as validated until mandatory tests/demos actually passed. If blocked: mark changes as development candidate, report exact blocker, commands and outstanding checks. Do not delete previous exports or publish unverifiable v2.3.

## 14. Documentation, code quality, and acceptance checklist

Update root AGENTS.md with task authoring and logical pool invariants; README, architecture.MD, system docs, API/Swagger, configuration reference, example definitions, deployment and migration guide. Include sequence diagram and ERD for final *actual implementation* rather than mirroring aspirational examples. Explain two execution host types plus separate dispatcher. Document limitations and rollback/drain strategy.

- [ ] Two execution application projects only; dispatcher unchanged.
- [ ] Logical queue/identity/pool registration verified and per-pool capacities bounded.
- [ ] No broken previous deployments or immutable hash changes.
- [ ] All new authoring via scoped project API/YAML/SDK; no user-controlled code.
- [ ] Task-only demo uses HTTP/MCP and deterministic rules without new business module code.
- [ ] Exact pinned capability, operation and interpreter version.
- [ ] Input/output validated; external success requires confirmed receipt; no bypass of IToolInvoker/IModelGateway.
- [ ] Mutation safe by default; explicit approval with exact input; no agent mutation.
- [ ] Rules deterministic and bounded, no network/clock/random or hidden LLM.
- [ ] Project grants and connection secrets isolated, CAS/revocation enforced.
- [ ] E2E, migration, compatibility, duplicate worker/fault cases verified.
- [ ] Docs match actual code; release evidence and residual risks stated.

## 15. Codex execution prompt

Copy this prompt after placing this document in repository docs, e.g. docs/refactoring/execution-workers-and-tasks.md.

> You are the Staff Engineer implementing the WionAgent execution worker consolidation and declarative task runtime refactor. Read AGENTS.md, the actual baseline source, and this specification end-to-end. Use the validated v2.2 baseline; if you have only an unverified preview, first establish a validated baseline and report blockers. Execute phases 0–8 sequentially, in small reviewable commits. Preserve all legacy immutable pins, queue/workflow/activity identities, approval semantics, tenant security, receipts, hierarchical budget controls and all regression demos. Do not add an alternative workflow engine or arbitrary evaluator scripting. Keep exactly two execution worker application types plus the separate infrastructure dispatcher, with logical pool authorization and concurrency isolation. Implement the approved declarative HTTP/MCP/rule tasks and project-scoped API; reuse existing publication, step journal, tool permission, claim and storage boundaries. Treat the illustrative code as target design, adapt to real versions and conventions. Run the specified tests and demos, record actual evidence, fix failures before continuing. If any material scope/compatibility decision is unresolved, document an ADR and obtain approval instead of silently weakening an invariant. Do not claim production readiness or export a validated release without meeting §13.

**Review question at each commit:** What authority changed? What state or identity is stable? What happens if the worker dies between each durable write and external send? Does this change make operating WionAgent simpler without reducing correctness?

---

End of implementation specification.
