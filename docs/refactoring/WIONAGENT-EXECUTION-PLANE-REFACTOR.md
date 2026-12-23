# WionAgent — Execution Plane Refactoring Specification

**Version:** 1.0 · **Status:** Proposed implementation baseline · **Updated:** 2026-12-22  
**Audience:** Codex, Staff/Senior Software Engineers, reviewers  
**Scope:** .NET, Temporal, PostgreSQL, Microsoft Agent Framework (MAF)  
**Source:** `onboarding.md` (292 lines, snapshot attached to the architecture review), plus the preceding Execution Plane architecture review.

> **Mission:** Simplify without weakening guarantees. Reduce unnecessary abstraction, clarify ownership, improve extension points and operating cost while preserving durable execution, tenant isolation, execution authority, idempotency, release policy and FinOps.

This document is the implementation roadmap and working contract for Codex, not a greenfield architecture proposal. The onboarding document describes the source as it existed when written; this specification has not inspected the live repository, compiled its code or measured performance. Every phase must begin by checking the actual source. Target names and illustrative C# signatures below are proposed; existing wire contracts, identity rules, security semantics and transactional behavior take precedence over examples.

---

## 0. How Codex must use this document

1. Read repository root `AGENTS.md`, all applicable nested `AGENTS.md`, this specification, existing architecture/onboarding documents, project references and current tests.
2. Implement **one phase per PR/changeset** in the ordered roadmap. Do not combine unrelated cleanup with behavior changes. Do not implement future capabilities just to justify abstractions.
3. Before editing, report observed current state: paths, callers, registrations, contracts, transaction boundaries, test coverage and differences from this document.
4. Safeguard public and persisted contracts. If a suggested rename/removal is incompatible with an existing consumer, use an internal migration or retain the contract and explain why.
5. Follow the mandatory C# formatting in §3 for **every newly created or modified member**, including tests and XML documentation.
6. Add/maintain regression tests, run repository build/test gates, and update documentation for the phase. Never claim a test passed unless it was actually run.
7. Stop if an invariant cannot be preserved, the code contradicts a mandatory assumption, or a change requires an unauthorized migration of durable histories, stored data or security boundaries. Report the specific conflict and alternatives.
8. Keep Execution Plane independently buildable and testable with its own PostgreSQL/Temporal fixture and mock providers. No new runtime dependency on Control Plane API process.

### 0.1 Priorities and definition of success

| Priority | Outcome |
|---|---|
| P0 | Remove genuinely unused contracts, eliminate interface bypasses where warranted, preserve existing behavior. |
| P1 | Consolidate workflow/task hosting, establish reusable step lifecycle and MAF runtime, separate model/tool ownership, profile scale. |
| P2 | Naming/organization refinements and future extension design only after P0/P1 verification. |

Success is **not** measured by a predetermined interface count. It is measured by fewer unnecessary layers, explicit contracts, a readable call graph, independently testable modules, identical durable semantics, and measured improvements or no regression on representative workloads.

### 0.2 Out of scope

- Rewriting Temporal orchestration or replacing PostgreSQL.
- Changing published DSL `dag-v5`, execution identity derivation, approval semantics, run status state machine or authorization rules as a side effect of refactoring.
- Changing public Control Plane/SDK contracts without an explicit compatibility plan.
- Introducing Redis, another message broker, event sourcing or a generic workflow framework without evidence.
- Introducing remote agent/A2A, new model capabilities, arbitrary code execution or expanded permissions as part of cleanup.
- Unrelated persistence migration refactors. Use the repository's existing schema ownership/migration process; any required schema change needs a separate migration plan and integration tests.

---

## 1. Verified baseline from onboarding

### 1.1 Components and deployables

| Existing process | Pool | Source of work | Existing responsibility |
|---|---|---|---|
| `DurableDispatch.Worker` | `dispatch` | PostgreSQL outbox and projection | Start/approval/cancel delivery, ACK/retry, terminal observation. |
| `Execution.Workflow.Worker` | `task` | `wionagent.workflow.v4` | `DynamicWorkflow`, plan load and control activities. |
| `Execution.Task.Worker` | `task` | `wionagent.task.v1` | Task activity, executor registry, pure/custom/connector task execution. |
| `Execution.Agent.Worker` | `agent` | `wionagent.agent.v3` | Agent activity, MAF, model gateway and pinned read-only function calls. |

- The published plan is `dag-v5`; the registered workflow type is `wionagent.dynamic-workflow.v4`.
- `ExecutionTopology.Queue` derives queues from project scope; preserve the actual convention including local-scope exceptions.
- `ExecutionTopology.WorkflowId` produces a stable ID `wionagent/{org:N}/{project:N}/{run:N}`.
- `ExecutionHostIdentity.DiscoverAsync`, `SharedTemporalWorkers`, `TaskPoolWorkerSlots` and `TemporalHost` coordinate assignment, pollers, slots and Temporal client usage.
- PostgreSQL is authoritative for cursor, run state, receipts, artifacts, authority, approvals and costs. Temporal is authoritative for orchestration history, activity scheduling and timers.
- PublishedCatalog already caches immutable, verified snapshots keyed by project, deployment ID and manifest digest; do not implement a duplicate cache.
- Existing parallel join already batch-verifies branch receipts.
- Existing agent context includes grounding/knowledge, live ACL, memory from completed receipts, conversation snapshot and optional confirmed tool evidence. Do not replace it with a simplified context provider.
- Agent function execution is bounded by pinned read-only function semantics and separate model call slots, receipts and accounting.

### 1.2 Current call graph (simplified)

```mermaid
flowchart TD
    CP[Control Plane admission] --> DB[(PostgreSQL)]
    DB --> D[DurableDispatchService]
    D --> E[TemporalWorkflowEngine]
    E --> T[Temporal]
    T --> W[DynamicWorkflow]
    W --> C[DynamicControlActivities]
    W --> TA[TaskActivities]
    W --> AA[DynamicAgentActivities]
    TA --> N[DynamicNodeExecutor]
    AA --> N
    C --> N
    N --> P[DynamicStepPreparation]
    N --> TR[ITaskRuntime / TaskRuntime]
    N --> AR[IAgentRuntime / MafAgentRuntime]
    AR --> MI[IMafAgentInvoker / MafAgentInvoker]
    MI --> MG[IModelGateway]
    TR --> TG[IToolInvoker]
    MI --> TG
    N --> J[DynamicStepJournal]
    J --> DB
    MG --> DB
    TG --> DB
```

### 1.3 Findings to validate in the source

| Finding from catalog | Risk | Target |
|---|---|---|
| Dispatcher constructs concrete Temporal engine despite `IWorkflowEngine`. | Incomplete port, weak dispatcher isolation. | Typed notifications on engine port; dispatcher uses DI/factory appropriately. |
| PublishedCatalog called as concrete because `ReadForRunAsync` is not on port. | Incomplete abstraction. | Complete narrow read contract for bound runs; keep transactional primitives internal. |
| Authorizer also implements/casts to `IRunTraceContext`. | Ambient coupling and lifetime ambiguity. | Bind returns scoped lease/context data with trace metadata. |
| `MafAgentRuntime` delegates to `IMafAgentInvoker`. | Indirection without a demonstrated extension point. | One agent runtime entry; concrete session helpers where justified. |
| Provider preflight discovered with runtime interface test. | A security-relevant capability can become optional. | Required model provider dispatch protocol. |
| Model gateway owned by MAF; tool gateway owned by infrastructure. | Poor reuse and dependency ownership. | Model/tool modules independent of framework/persistence. |
| Workflow and task workers use same grant but separate deployment/slot topology. | Deployment and assignment overhead. | One task host; maintain queue and resource isolation. |
| Sixteen declared contracts not in `dag-v5` execution path. | Dead code or premature extension seams. | Audit whole repository; remove/move/defer only after proof. |

**Do not treat a finding about catalog usage as proof of a bug or a performance regression.** Validate the actual repository before changing any contract.

---

## 2. Non-negotiable invariants

Use this invariant register in every phase review. If a phase touches a row, it must supply a regression test or evidence the row is unaffected.

| ID | Invariant | Required preservation |
|---|---|---|
| INV-01 | Admission atomicity | Run, encrypted input artifact and start outbox command are committed together; fork admission also creates activation atomically when applicable. HTTP acceptance only follows commit. |
| INV-02 | Pinned execution | Exact plan, manifest digest, immutable version/hash, node/capability pins and valid input lineage. Read-only cached content never substitutes for live grants. |
| INV-03 | Stable identities | Scope, run/deployment/manifest, workflow ID/type, temporal run ID, activity name/ID/attempt, invocation ID, command ID, model call slot and tool action identity remain compatible. |
| INV-04 | Ordered durable delivery | Claim with delivery lease/fence; existing predecessor/order checks, retries/backoff/dead behavior preserved. No RPC inside claim transaction. |
| INV-05 | ACK/bind race | First activity may bind before outbox ACK; both paths must accept only the same exact engine run ID; reject mismatches. |
| INV-06 | Activity authorization | Every activity validates real Temporal metadata and current assignment, credential, scope, run, queue/type, permission, attempt and live lease/fence. |
| INV-07 | Scope and isolation | New DI/activity scope per execution. No cross-project, cross-run or stale-fence access. No singleton captures activity-scoped services. |
| INV-08 | Prepare/replay | Journal returns the exact previously committed receipt for a valid retry; missing, inconsistent or mismatched input/identity must not authorize a new execution. |
| INV-09 | External dispatch | Model/tool dispatch requires durably committed exact permit. Live authorization/preflight/mutation approval immediately before I/O. No sends on replay, unknown dispatch or unauthorized request. |
| INV-10 | External outcome | Distinguish confirmed, definitively not sent and unknown outcomes; do not infer not-sent from a timeout/cancellation. No hidden retries by adapter/SDK unless the existing approved protocol explicitly permits them. |
| INV-11 | Model accounting | Claim, budget reserve and ledger state atomic as currently designed; known usage settled once; uncertain liability retained and reconciled. Preserve pricing/slot/fingerprint bindings. |
| INV-12 | Tool side effects | Exact approved edge and approved input for mutations. Confirmed receipt and authorized output artifact committed together. Use provider idempotency where supported without promising exactly-once external side effects. |
| INV-13 | Step commit | Correct release policy, lease, pin, input/attempt, cursor and verified output/receipt. Receipt, pure-output artifact and graph transition remain atomic in the existing transaction. |
| INV-14 | Lock ordering | Preserve existing project-policy-before-run lock ordering on release-sensitive paths and all other verified orderings. Keep transactions short and no external I/O inside them. |
| INV-15 | Parallel execution | Pinned activation/membership/order, all-settled handling of ordinary activity failures, batch receipt validation; unknown/reconciliation precedence and cancellation behavior preserved. |
| INV-16 | Approval/cancel | DB clock/deadline, race-safe authoritative choice and exact notification command ID. Notification/ACK is not business approval or terminal state. Cancellation targets exact mapped execution. |
| INV-17 | Finalization | DB accepted output only after source artifact, live deployment/grant/context/release verification and terminal commit. Memory CAS with consent in finalization only as currently supported. |
| INV-18 | Terminal reconciliation | DB remains authoritative; inspect exact engine execution with projection lease. Closed engine with unresolved/uncertain state follows existing reconciliation rules, including Temporal Completed without committed DB result. |
| INV-19 | Privacy | No raw artifact, prompt, tool output, credentials, secrets or sensitive personal data in logs/trace/metrics/Temporal payload when not explicitly permitted. Preserve encryption and payload bounds. |
| INV-20 | Temporal determinism | Workflow remains deterministic; no DB, network, wall-clock, randomness or non-deterministic code in workflow interpreter. Existing history must replay with compatible registrations and commands. |

Any proposal that weakens these rules is a **new feature/architecture change**, not this refactor.

---

## 3. Mandatory C# coding and formatting convention

**Applies to all Codex tasks in WionAgent**, not only this refactor. The block below is written to be copied into the repository root `AGENTS.md` under a dedicated heading. If existing nested rules conflict, reconcile them explicitly before edits; do not silently overwrite project-specific instructions.

### 3.1 Copy-ready AGENTS.md rules

<!-- BEGIN AGENTS.md RULES -->

#### WionAgent C# code style — mandatory

- Follow repository .NET target, nullable settings, analyzers, project reference rules and established Result pattern. Do not introduce new language/runtime dependencies merely for syntax.
- Use four spaces per indentation level, LF line endings where consistent with the repository, Allman braces, meaningful names and one responsibility per method. No tabs or trailing whitespace.
- Prefer sealed implementations where subclassing is not intended. Use primary constructors for simple DI services where the project's language version allows them; use conventional constructors when initialization, validation or compatibility requires them.
- For primary constructors with multiple dependencies, place the first parameter on the line below the type name and **one parameter per line**. Preserve the style in the canonical example.
- For methods with more than one parameter (especially asynchronous contracts or delegates), put parameters on separate lines. Keep a simple short zero/one-parameter method on one line where readable. Align wrapped generic delegates as in the example.
- Chain multi-step async calls on a new indented line when assigning/returning a nontrivial awaited result. Do not expand every short expression mechanically. Prefer one line for short calls or property access when clear.
- Aim for at most 100 columns; use up to 120 when wrapping harms comprehension (e.g., signatures or literals). Do not break strings, raw SQL, protocol tokens or wire values solely for line length.
- Separate validation, early returns, execution, and persistence with a blank line where they represent distinct logical steps. Use the Result pattern consistently. Do not wrap a single simple guard return in redundant braces if the local repository style permits it; multi-statement branches always use braces. Never use compressed multi-statement one-line bodies.
- No leading underscores for primary-constructor dependency parameters. Existing conventional private-field naming follows repository rules; do not mass-rename fields.
- Prefer explicit and intention-revealing types at architectural boundaries; `var` is appropriate when inferred type or purpose is evident.
- Name async methods with `Async`. Propagate `CancellationToken` with the established signature convention. A short `ct` is acceptable in internal code; use consistent names on public contracts.
- Keep cancellation/outcome classification semantics. Do not catch all exceptions and convert them into success or a generic failure. Do not retry unknown side effects.
- Use concise English XML documentation for public/SDK contracts and non-obvious semantics. Document invariants, not line-by-line mechanics.
- **XML documentation MUST use separate lines for opening tag, content and closing tag. Never place the description and XML summary tags on one line.** Apply the same rule to multiline remarks/examples and prefer it for value/param/returns when they need explanation.
- Do not write useless XML summaries that merely repeat a self-explanatory method name. Preserve existing required public API documentation.
- No sweeping reformat-only diffs outside edited files. Match the example while preserving existing code behavior and explicit serialized names.
- For changed C# files, check formatting and reject inline `/// <summary>description</summary>` or a summary description adjacent to the opening/closing tag. Add automated style checks only for the appropriate repository scope.

Canonical example:

```csharp
/// <summary>
/// Coordinates the prepare, execute, and commit phases of a step.
/// </summary>
public sealed class StepExecutionPipeline(
    StepPreparation preparation,
    StepCommitter committer)
{
    public async Task<Result<StepResult>> ExecuteAsync(
        StepExecutionRequest request,
        Func<PreparedStep, CancellationToken,
            Task<Result<StepOutput>>> execute,
        CancellationToken ct)
    {
        var prepared = await preparation
            .PrepareAsync(request, ct);

        if (prepared.IsFailure)
            return prepared.Error;

        if (prepared.Value.CommittedResult is { } result)
            return result;

        var output = await execute(prepared.Value, ct);

        return await committer
            .CommitAsync(prepared.Value, output, ct);
    }
}
```

Incorrect XML comment (forbidden):

```text
/// <summary>Coordinates step execution.</summary>
```

Correct XML comment:

```csharp
/// <summary>
/// Coordinates step execution.
/// </summary>
/// <remarks>
/// The durable commit must verify the current lease and execution fence.
/// </remarks>
```

<!-- END AGENTS.md RULES -->

**Note:** The canonical class is the formatting sample requested by the maintainer. It is not a complete durable execution implementation; see §7 for required failure/replay/admission behavior.

### 3.2 Codex enforcement checklist

- [ ] Existing scoped AGENTS instructions read; this convention appended to root AGENTS.md in Phase 0 (authorized repository edit, not a separate competing instruction file).
- [ ] New/changed public XML summary tags are on their own lines.
- [ ] Multi-parameter constructors and method signatures match canonical layout.
- [ ] No unrelated whole-file or repository-wide formatting changes.
- [ ] Run existing formatting/analyzer command where supported (e.g. `dotnet format WionAgent.sln --verify-no-changes` if compatible with the pinned SDK and repository policy; avoid auto-reformatting unrelated files).
- [ ] Review diff; report any pre-existing style failures separately.

Suggested CI/manual guard: inspect added C# lines or the changed members for `^\s*///\s*<summary>\s*\S` or `^\s*///\s*\S.*</summary>\s*$`. Use a Roslyn-based analyzer if robust syntax-aware enforcement is needed; a regex is only a lightweight check and must not flag valid tag-only closing lines. Do not apply it indiscriminately to this Markdown document or legacy files. Existing `.editorconfig` remains the formatting baseline, with supplemental project instructions for conventions not expressible there.

---

## 4. Target topology and dependency design

### ADR-01 — Two execution worker types, dispatch isolated

**Decision:** Merge the workflow and task hosts into `Execution.Task.Worker` and retain `Execution.Agent.Worker`. Keep a separate `DurableDispatch.Worker` as the infrastructure dispatch/projection service in the default production target.

This means two **execution worker types** plus one dispatcher deployable (three deployables total). Earlier direction discussed two workers only; if the requirement is exactly two deployable processes including dispatcher, seek approval before co-hosting the dispatcher. Co-hosting requires isolated dispatch credentials, data source/connection pool, DI scope, concurrency, readiness and fault recovery. It is not the default in this spec.

```mermaid
flowchart TD
    CP[Control Plane] --> DB[(PostgreSQL: authoritative state)]
    DB --> D[DurableDispatch.Worker]
    D --> T[Temporal]
    T -->|wionagent.workflow.v4| TW[Execution.Task.Worker]
    T -->|wionagent.task.v1| TW
    T -->|wionagent.agent.v3| AW[Execution.Agent.Worker]
    TW --> G[Task runtime + control activities]
    AW --> A[MAF runtime + model gateway]
    G --> U[Tool gateway]
    A --> U
    G --> DB
    A --> DB
    U --> DB
```

| Host | Independently managed capacity | Credentials |
|---|---|---|
| DurableDispatch.Worker | Outbox delivery batch, RPC concurrency, projection loop | dispatch |
| Execution.Task.Worker | Workflow-task pollers; control-activity slots; deterministic/business/connector activity slots and HTTP concurrency | task |
| Execution.Agent.Worker | Agent activity slots, inference capacity, read-only tool concurrency | agent |

Merging hosts does **not** mean merging queues. Keep queue family, scoped queue naming, registered activity/workflow type, namespace, retry/timeout and activity IDs. Keep task function behavior pinned to capability and credential.

**Migration:**

1. Inventory actual worker registrations, assignment discovery, grants, slot allocation, queue suffixes, current deployments and shutdown behavior.
2. Add workflow queue pollers and control-activity registrations to Task Worker behind safe deployment configuration. Use one shared Temporal client where existing lifecycle supports it; maintain independent worker options/slots per queue.
3. Ensure the Task Worker doesn't acquire agent/dispatch permissions. Never bind dispatch pool via a task credential.
4. Test old Workflow Worker and new Task Worker polling concurrently only if histories and registrations are proven compatible. Otherwise use the repository's compatible rollout/version routing procedure.
5. Validate task load does not starve workflow/control activities. Preserve readiness of both queue registrations and clean shutdown per poller.
6. Drain/remove original Workflow Worker deployment only after verification. Update manifests, CI, local compose/test runner, assignments, health/metrics and docs. Maintain rollback path by restoring old hosts and disabling new workflow polling.

### ADR-02 — Organize by responsibility, not one project per interface

Target project/folder sketch (adapt to actual solution names; keep existing root and namespace conventions):

```text
src/ExecutionPlane/
├── Runtime.Abstractions/
│   ├── Execution/
│   ├── Workflows/
│   ├── Tasks/
│   ├── Agents/
│   ├── Models/
│   ├── Tools/
│   └── Artifacts/
├── Runtime.Core/
│   ├── Execution/
│   ├── Graph/
│   ├── Approvals/
│   └── Finalization/
├── Runtime.Temporal/
│   ├── Workflows/
│   ├── Activities/
│   ├── Dispatch/
│   └── Hosting/
├── Runtime.Tasks/
│   ├── Execution/
│   ├── Rules/
│   ├── Connectors/
│   └── BusinessActivities/
├── Runtime.MAF/
│   ├── Runtime/
│   ├── Sessions/
│   ├── Context/
│   ├── Guardrails/
│   └── Pipeline/
├── Runtime.Models/
│   ├── Gateway/
│   ├── Providers/
│   ├── Pricing/
│   └── Capacity/
├── Runtime.Tools/
│   ├── Gateway/
│   ├── Adapters/
│   └── Policies/
├── Runtime.Infrastructure/
│   ├── Authorization/
│   ├── Admission/
│   ├── Publication/
│   ├── Outbox/
│   ├── Execution/
│   ├── Artifacts/
│   ├── FinOps/
│   └── ToolCalls/
├── Workers/
│   ├── DurableDispatch.Worker/
│   ├── Execution.Task.Worker/
│   ├── Execution.Agent.Worker/
│   └── Execution.Workflow.Worker/  # split-host rollback
└── tests/
```

The target is an ownership map, not an instruction to move every class immediately. Introduce projects only when boundaries can be enforced by references and independently tested; start with logical folders if extracting transactional code would create excessive ports.

The [Execution Plane source layout](../../src/ExecutionPlane/architecture.md#source-layout) records the folders in use and where the PostgreSQL lifecycle code lives.
The [legacy source map](legacy-execution-plane/README.md) pairs retired source snapshots with their current implementations.

```mermaid
flowchart TD
    H[Worker hosts / composition roots] --> T[Runtime.Temporal]
    H --> C[Runtime.Core]
    H --> MA[Runtime.MAF]
    H --> TA[Runtime.Tasks]
    H --> M[Runtime.Models]
    H --> G[Runtime.Tools]
    H --> I[Runtime.Infrastructure]
    T --> C
    T --> AB[Runtime.Abstractions]
    C --> AB
    MA --> AB
    TA --> AB
    TA --> SDK[Business.Sdk]
    M --> AB
    G --> AB
    I --> AB
    I --> C
```

Rules:

- Arrows denote allowed reference direction, not mandatory references. No circular dependency. A worker may reference modules for composition only; host-specific adapter composition may remain there if justified.
- Core has no dependencies on Temporal, MAF, PostgreSQL/Npgsql/EF, transport adapters or hosts. Temporal metadata is mapped at the Temporal boundary. Core takes adapter-neutral inputs.
- MAF is a consumer of model and tool ports, never of PostgreSQL classes.
- Tasks must not depend on MAF; Models must not depend on MAF or Tasks; Tools must not depend on MAF or Tasks.
- Infrastructure implements persistence and transaction-bound authorization. It may reference Core's stable pure rules/data if necessary, never the other way around. SQL transaction primitives and fence checks remain in Infrastructure.
- No new runtime dependency on Control Plane API. Shared published contracts and schema ownership are explicitly versioned; execution tests provision dependencies independently.
- A new interface is justified by a module boundary, replaceable adapter, real test seam, or supported extension point. Dependency injection alone is not justification.
- Do not make a new project for each store, registry, policy or pipeline. Do not introduce a generic repository/unit-of-work to hide transaction semantics.

---

## 5. Interface migration catalog

All mappings are implementation decisions **conditional on full reference audit**. Record all callers, DI keys, tests, SDK/public exports, reflection registration, serialized names and external composition. Preserve compatibility wrappers if external consumers exist. Existing names are taken from the onboarding catalog; re-check the current repository.

### 5.1 Active contracts

| Existing interface/class | Target | Action and reasoning |
|---|---|---|
| `IWorkflowEngine` | `IWorkflowEngine` | Keep; add typed approval notification using existing concrete signature/result. Retain `SignalAsync` if any supported callers. Use interface in dispatcher. |
| `IWorkflowAdmissionReader` | `IRunAdmissionReader` | Rename; preserve exact admission matching and credential checks. |
| `IRunActivityAuthorizer` | `IActivityAuthority` | Rename; keep bind/check/release lifecycle and transaction-bound live authority. |
| `IRunTraceContext` | Bound context/lease result | Remove after trace propagation migrated to immutable, scoped context. Not an authorization token. |
| `IPublishedExecutionReader` | Same | Complete bound-run read API with exact scope/digest; do not expose unrestricted reads. |
| `IRunJsonArtifacts` | `IRunJsonArtifactStore` | Rename; make persistence semantics explicit while retaining JSON-only constraints. Broader `IRunArtifactStore` deferred until actual non-JSON support. |
| `IExecutionPolicy` | `ICapabilityExecutionPolicy` | Rename; characterize keyed model/tool usage. Keep distinct live tool authority and mutation checks. |
| `ITaskRuntime` | `TaskRuntime` or retain port | Remove only if callers can depend on concrete runtime legitimately without reversing module dependencies or losing test substitution. Retain across module boundary if needed. |
| `ITaskExecutor` | Same | Keep real TaskKind extension seam; preserve pure output vs artifact ref semantics. |
| `IToolInvoker` | `IToolGateway` | Rename; retain InvokeTaskAsync/InvokeFunctionAsync as distinct entry points. |
| `IToolAdapter` | Same, internal | Keep keyed transport adapter seam and bound dispatch. |
| `IRegisteredBusinessActivity` | Same, internal SDK adapter | Keep typed registration bridge. |
| `IBusinessActivity<TInput,TOutput>` | Same | Public SDK contract; keep compatibility. |
| `IAgentRuntime` | Same | Public runtime boundary; keep separate from task execution. |
| `IMafAgentInvoker` | Remove / concrete helper if needed | Graft orchestration into `MafAgentRuntime`, preserve session/pipeline helpers. |
| `IPinnedAgentExecutionReader` | Same initially | Keep pin explicit; optional rename to `IAgentExecutionReader` only if this contract remains exclusively pin-verified. |
| `IAgentContextReader` | Same | Keep scoped grounding/memory/conversation/evidence read port and current ACL. |
| `IModelGateway` | Same | Keep independent model inference and accounting boundary. |
| `IModelCostPlanner` | `IModelQuotePlanner` | Rename if helpful: it computes a bounded quote using pins, not just raw prices. `IModelPricingProvider` would understate that responsibility. |
| `IExecutionCapacityLimiter` | `IModelCapacityLimiter` | Rename to actual current model-call scope; do not expand into generic worker scheduling. |
| `IModelCallStore` | Same | Keep separate model-call atomic accounting/receipt protocol. |
| `IModelProviderClient` + `IModelProviderPreflight` | `IModelProvider` | Merge required preflight+send protocol; no optional casts. Do not conflate preflight and external send. |

Refinements relative to the preceding review: JSON artifact store name retains media-type constraint; quote planner name reflects quote semantics; pinned reader name remains explicit until a reason to rename exists; removing `ITaskRuntime` must not violate dependency direction.

### 5.2 Sixteen contracts reported not wired into dag-v5

| Existing interface | Planned outcome | Reason / guard |
|---|---|---|
| `IWorkflowTemplateParser` | MOVE or DELETE | Publish-time concern. Move only if `Workflow.Planning` has consumers; otherwise remove. |
| `IWorkflowGraphValidator` | MOVE or DELETE | Graph validation owned by publishing/planning. |
| `IGraphPlanner` | DELETE if unused | Runtime consumes `CompiledWorkflowPlan`. |
| `IWorkflowReplayVerifier` | DELETE if unused | Existing tests use Temporal SDK WorkflowReplayer; no duplicate abstraction. |
| `IStepActivityDispatcher` | DELETE if unused | Interpreter schedules activities through Temporal SDK. |
| `IAgentRuntimeResolver` | DEFER / DELETE | Only one wired agent runtime; add resolver if multi-runtime routing becomes real. |
| `IRemoteAgentClient` | DEFER / DELETE | Add during actual A2A work with identity/policy/budget semantics. |
| `IContextProvider` | DELETE if unused | Current MAF context reader/pipeline covers active context needs. |
| `IAgentEvaluator` | MOVE / DEFER | Quality/evaluation ownership; avoid adding unused runtime hooks. |
| `IBusinessRuleEvaluator` | DELETE if unused | Existing DeterministicTaskEvaluator. |
| `IApprovalCoordinator` | DELETE if unused | Existing approval command store, executor and wait lifecycle. |
| `IDeploymentManifestReader` | CONSOLIDATE or DELETE | PublishedCatalog handles active snapshot read; do not merge unrelated manifest management APIs. |
| `IActionReceiptStore` | DELETE if unused | Tool/model receipt semantics separate. |
| `IExecutionJournalWriter` | DELETE if unused | Existing DynamicStepJournal. |
| `IRunBudget` | DELETE / DEFER | HierarchicalBudget and current model accounting. |
| `IWorkerHealthReader` | DELETE if unused | WorkerOperationsProbe. |

For each, evidence of unused means no supported references in production, tests, SDK consumers, DI/registration, public contracts, build-time code generators and packaging. Search the whole repository, not just ExecutionPlane. If a contract is public and potentially externally consumed, do not delete merely because internal references are absent: classify and obtain approval or retain with explicit deprecation path.

### 5.3 Concrete class naming candidates

| Existing | Target | Constraint |
|---|---|---|
| DynamicWorkflow | CompiledPlanWorkflow | Preserve registered workflow type exactly. |
| DynamicActivityOptions | ExecutionActivityOptions | Preserve scheduling names/options/IDs. |
| DynamicControlActivities | WorkflowControlActivities | Preserve registered activity types. |
| DynamicAgentActivities | AgentActivities | Preserve registered activity types. |
| DynamicPlanReader | ExecutionPlanReader | Keep trusted bound-run read. |
| DynamicNodeExecutor | StepExecutionPipeline | Do only after lifecycle responsibilities clarified. |
| DynamicStepPreparation | StepPreparation | Keep prepare transaction. |
| DynamicStepJournal | StepCommitter | Keep transactional commit; may remain Infrastructure. |
| DynamicRunFinalizer | RunFinalizer | Keep terminal/memory transaction. |
| GraphControlExecutor | ControlNodeExecutor | Keep specialized join/map behavior. |
| ControlStepWriter | ControlStepCommitter | Keep control commit rules. |
| GovernedToolTaskExecutor | ConnectorTaskExecutor | Keep governance; rename must not imply bypass. |
| RunActivityAuthorizer | ActivityAuthority | Retain live access/fence check boundary. |
| ActivityScope | ActivityExecutionScope | Keep scope disposal, heartbeat, cleanup. |
| LocalCapacityLimiter | LocalModelCapacityLimiter | Model calls only. |
| PublishedCatalog | PublishedExecutionCatalog | Immutable pin verification unchanged. |
| PostgresJsonArtifacts | PostgresRunJsonArtifactStore | JSON bounds/encryption unchanged. |
| PinnedModelCostPlanner | PinnedModelQuotePlanner | Exact route/price pins unchanged. |
| ToolInvoker | ToolGateway | No external send protocol changes. |

Rename C# symbols/files mechanically only after recording explicit wire names and generation points. Never bulk-replace strings in persisted data, workflow history, route names, queue names, diagnostics contracts, error codes, DI keys or schema.

### 5.4 Naming glossary

Runtime = orchestrates execution of a capability. Executor = executes one node/task kind. Gateway = external boundary enforcing policy/accounting. Adapter = transport/protocol mapping. Reader = read-only scoped lookup. Store = persistence/transaction lifecycle. Authority = lease, credential, identity and fence verification. Policy = action permission decision. Committer = atomic authoritative result transition. Registry = validated registration lookup. Pipeline = explicit ordered processing. Finalizer = run completion lifecycle.

---

## 6. Contract changes — Workflow, authority and publication

### 6.1 Workflow engine port

- Workflow dispatch through [IWorkflowEngine](../../src/ExecutionPlane/Runtime.Abstractions/Workflows/IWorkflowEngine.cs),
  [TemporalWorkflowEngine](../../src/ExecutionPlane/Runtime.Temporal/Dispatch/TemporalWorkflowEngine.cs),
  [DurableDispatchService](../../src/ExecutionPlane/Workers/DurableDispatch.Worker/DurableDispatchService.cs), and
  [the admission reader](../../src/ExecutionPlane/Runtime.Infrastructure/Admission/PostgresRunStore.AdmissionReader.cs).

Required behavior: start only from an exact committed admission; recover already-started execution by verifying type/memo `wion_admission`; notify approval by the existing bound notice and exact mapped run; cancel and inspect exact execution.

Contract sketch (names of request/result types illustrative; copy signatures from concrete source and preserve command IDs and result classification):

```csharp
public interface IWorkflowEngine
{
    Task<Result<WorkflowHandle>> StartAsync(
        WorkflowStart request,
        CancellationToken ct);

    Task<Result> NotifyApprovalAsync(
        WorkflowHandle handle,
        ApprovalNotice notice,
        CancellationToken ct);

    Task<Result> RequestCancellationAsync(
        WorkflowHandle handle,
        CancellationToken ct);

    Task<Result<WorkflowExecutionStatus>> InspectAsync(
        WorkflowHandle handle,
        CancellationToken ct);
}
```

Do not lose an existing cancellation command identity or result payload by copying the sketch. Keep existing `SignalAsync` until reference and public contract review proves removal safe.

Implementation:

1. Move exact concrete notification signature to the interface (retain other methods). Add compile-time interface implementation and unit tests with fake engine.
2. Replace direct concrete construction in dispatcher with the appropriate registered engine; if project identity/client must vary, use the existing scoped composition/factory rather than singleton capture.
3. Preserve dispatch/project scope on admission reader and engine; compare persisted start exactly before Temporal RPC.
4. Consider introducing a narrow `IExecutionOutbox` only if dispatcher separation truly requires it. Keep delivery and projection leases/fences distinct, preserve order, retry, terminal observation contracts. Do not create a generic queue.
5. Do not conflate RPC acknowledgement with approval, cancellation completion or DB terminal state.

### 6.2 Activity authority and immutable scoped context

- Scoped authority through [ActivityScope](../../src/ExecutionPlane/Runtime.Temporal/Activities/ActivityScope.cs),
  [RunActivityAuthorizer](../../src/ExecutionPlane/Runtime.Infrastructure/Authorization/RunActivityAuthorizer.cs),
  [RunActivityBindingStore](../../src/ExecutionPlane/Runtime.Infrastructure/Authorization/RunActivityBindingStore.cs), and
  [BoundActivityContext](../../src/ExecutionPlane/Runtime.Abstractions/Execution/BoundActivityContext.cs).

Move trace data into the bound activity result or an immutable context created exclusively by successful bind. Context carries the verified scope/lease/deployment/trace identity, not credentials or raw artifact JSON.

Sketch:

```csharp
/// <summary>
/// Represents data bound to one authenticated activity attempt.
/// </summary>
public sealed record ActivityExecutionContext(
    ExecutionScope Scope,
    ActivityExecutionLease Lease,
    DeploymentPin Deployment,
    ActivityContext TraceContext);
```

```csharp
public interface IActivityAuthority
{
    Task<Result<ActivityExecutionLease>> BindAsync(
        ActivityBindingRequest request,
        CancellationToken ct);

    Task<Result> VerifyAsync(
        ActivityExecutionLease lease,
        ExecutionPermission permission,
        CancellationToken ct);

    Task ReleaseAsync(
        ActivityExecutionLease lease,
        CancellationToken ct);
}
```

The context DTO/lease types above are illustrative. Keep all existing heartbeat/renewal/fence/transaction-aware APIs or internal equivalents; release must use exact lease and not cancel another attempt. If bind returns the context directly, a separate trace accessor is unnecessary.

- `ActivityExecutionScope` derives binding request from Temporal SDK metadata, validates actual metadata, opens DI scope, binds project/credential, sets trace context, coordinates heartbeat and invokes finally-based cleanup.
- A caller must not construct a fake context as proof of access. Do not serialize lease authority into Temporal history or accept it from business input.
- Live transaction-bound verification remains inside the store using the current transaction. A preflight VerifyAsync outside the transaction cannot replace it (TOCTOU).
- Respect cancellation and bounded cleanup policy; lease cleanup must not mask the original outcome or release another fence.
- Test context isolation across concurrent activities in same worker, scoped grants and trace propagation.

### 6.3 Published execution and artifacts

- Published execution and artifact readers in [PublishedCatalog](../../src/ExecutionPlane/Runtime.Infrastructure/Publication/PublishedCatalog.cs),
  [PinnedAgentExecutionReader](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Agents/PinnedAgentExecutionReader.cs),
  [DynamicPlanReader](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicPlanReader.cs), and
  [PostgresJsonArtifacts](../../src/ExecutionPlane/Runtime.Infrastructure/Artifacts/PostgresJsonArtifacts.cs).

- Complete `IPublishedExecutionReader` with the actual bound `ReadForRunAsync` contract needed by consumers. Preserve trusted run digest, exact immutable verification and live authority; do not expose arbitrary digest as a trust source.
- `ReadForRunAsync` may need a scoped contract distinct from an operator read path. Do not collapse differing permissions simply to reduce method count.
- Existing cache is immutable and partitioned by scope/deployment/digest; do not cache revocation/lease/credential checks or bypass them on cache hit.
- Rename `IRunJsonArtifacts` to `IRunJsonArtifactStore` (or retain old name if externally consumed). Retain existing operations, ID and ref validation, encryption, size/depth/duplicate-key policy as implemented.
- Pure task output uses existing transactional artifact primitives. Never replace same-transaction writes with separate calls to a public artifact store.
- Rename keyed `IExecutionPolicy` to `ICapabilityExecutionPolicy` where consumed; preserve keys `wionagent:model` and `wionagent:tool`, exact capability/pin checks and actual live policy calls. Remove unused registrations only after proof.

---

## 7. Step execution lifecycle

### ADR-03 — Common orchestration; specialized commits preserved

- [StepExecutionPipeline](../../src/ExecutionPlane/Runtime.Core/Execution/StepExecutionPipeline.cs)
  uses [DynamicStepPreparation](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepPreparation.cs)
  and [DynamicStepJournal](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepJournal.cs).
  The specialized transactions are in [graph execution](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Graph),
  [approval execution](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Approvals), and
  [run finalization](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Finalization).

```mermaid
flowchart TD
    A[ActivityExecutionScope: bind] --> P[StepPreparation transaction]
    P --> R{Exact committed receipt?}
    R -->|Yes| RE[Return existing result]
    R -->|No: prepared| X[Execute outside transaction]
    X --> O{Outcome}
    O --> C[Known candidate / known failure]
    O --> U[Unknown / cancellation according to protocol]
    C --> J[StepCommitter transaction]
    U --> J
    J --> V[Live verification + output/receipt checks]
    V --> S[Atomic receipt, artifact if applicable, graph progress]
```

The diagram shows a logical lifecycle, not a license to force every outcome through the same success commit. Existing unknown/cancel/error routes and reconciliation transitions must be preserved exactly.

| Component | Responsibilities | Must not do |
|---|---|---|
| ActivityExecutionScope | Temporal metadata, authority bind, DI scope, heartbeat/cleanup | Business execution or DB state transitions beyond lease lifecycle |
| StepPreparation | Validate exact cursor/activation/node/attempt, input lineage, pin, existing receipt, mark running | Call model/tool/provider or make stale authority permanent |
| StepExecutionPipeline | Orchestrate prepare/replay/execute/classify/commit for eligible nodes | Own SQL, issue raw external sends, hide cancellation, accept final output itself |
| TaskRuntime / IAgentRuntime | Execute prepared capability within scope | Bypass preparation, grant checks or commit |
| StepCommitter | Live verify, release policy, output verification, atomic receipt/graph transition | External I/O, accepting unverified candidate |
| ControlNodeExecutor | Specialized join/map/switch responsibilities | Infer results from Temporal return alone |
| RunFinalizer | Accepted output + terminal outcome + eligible memory CAS | Arbitrary mid-run memory writes |

### 7.1 Implementation sequence

1. Read current node execution and journal callers. Map success, deterministic failure, timeout, cancel, unknown, replay and partial-commit paths, including failures in preparation/commit.
2. Characterization test each category before restructuring. Record actual error/result types, status precedence, receipt behavior, SQL transaction/locks and calls.
3. Extract or rename a common orchestration path for task/agent/switch only where semantics coincide. Keep control activities, join/map, approvals and terminal finalization on specialized routes unless verified equivalent.
4. Preserve existing SQL transaction owner; keep `StepPreparation` and `StepCommitter` separate internal services, introduce narrow persistence ports only as needed for Core dependency rules. A concrete Infrastructure pipeline is preferable to extraction that violates boundary direction or hides transactionality.
5. Normalize prepared step data (immutable verified input, pins, receipt identity). Do not treat prepared data as ongoing live authority.
6. Ensure retry with matching committed receipt never calls execution delegate. Candidate output remains provisional until authoritative commit. Journal verifies external receipt identity/fingerprint and accepted candidate.
7. Release-sensitive operations check project-policy lock before run lock as currently required; pure output artifact, committed receipt, graph progression share transaction. Model/tool claim/confirm transactions remain separate.
8. Integrate with TaskActivities, AgentActivities, switch path without changing scheduling contracts.
9. Keep special graph and approval paths: activation identity and batch branch validation; DB-clock approval resolve and exact notification IDs; finalization accepted output and memory CAS.
10. Remove old wrappers only after all callers migrate; avoid double journaling.

### 7.2 Canonical orchestration sketch (not drop-in)

```csharp
/// <summary>
/// Coordinates an eligible prepared step through its execution lifecycle.
/// </summary>
public sealed class StepExecutionPipeline(
    StepPreparation preparation,
    StepCommitter committer)
{
    public async Task<Result<StepResult>> ExecuteAsync(
        StepExecutionRequest request,
        Func<PreparedStep, CancellationToken,
            Task<Result<StepOutput>>> execute,
        CancellationToken ct)
    {
        var prepared = await preparation
            .PrepareAsync(request, ct);

        if (prepared.IsFailure)
            return prepared.Error;

        if (prepared.Value.CommittedResult is { } result)
            return result;

        var output = await execute(prepared.Value, ct);

        return await committer
            .CommitAsync(prepared.Value, output, ct);
    }
}
```

The maintainer's example intentionally illustrates readability and flow. Real implementation must carry existing domain outcomes (not flatten unknown and cancellation into ordinary failure), preserve exception propagation and cleanup semantics, verify release/progress before commit and route failures appropriately. Existing typed outputs for pure JSON and artifact references must be retained. Do not replace current code with this sketch unconditionally.

### 7.3 Tests

- Matching replay returns committed result; delegate call count remains zero. Replay with mismatched fence/input identity fails according to actual policy.
- Fault/restart after prepare, after external permit, after external response, after confirm and after step commit.
- Concurrent prepare/commit for same invocation and separate parallel members; expected receipt/cursor only once.
- Live grant revoke or cancellation before release prevents success commit.
- Pure output artifact and receipt roll back together on induced commit error.
- Control join respects confirmed receipts and unknown precedence; finalizer does not expose unaccepted artifact.
- Scoped authority rejects stale lease, wrong queue/project/pin and cross-tenant references.

---

## 8. Task Runtime — declarative extension boundary

- Task dispatch through [TaskRuntime](../../src/ExecutionPlane/Runtime.Tasks/Execution/TaskRuntime.cs),
  [deterministic rules](../../src/ExecutionPlane/Runtime.Tasks/Rules/DeterministicTaskExecutor.cs),
  [BusinessActivityExecutor](../../src/ExecutionPlane/Runtime.Tasks/BusinessActivities/BusinessActivityExecutor.cs), and
  [GovernedToolTaskExecutor](../../src/ExecutionPlane/Runtime.Tasks/Connectors/GovernedToolTaskExecutor.cs).
  [Task Worker composition](../../src/ExecutionPlane/Workers/Execution.Task.Worker/TaskWorkerComposition.cs)
  wires these executors and the [Business SDK registration](../../src/SDK/Business.Sdk/Activities/BusinessActivityRegistration.cs).

Keep `ITaskExecutor` as the supported task-type extension point. Preserve typed SDK `IBusinessActivity<TInput,TOutput>`, descriptors and keyed registration. The `ITaskRuntime` decision depends on actual project references and tests: remove it only if no legitimate module boundary or substitution remains. Do not move task-specific logic into Core or reference Runtime.Tasks unnecessarily to delete one interface.

```mermaid
flowchart TD
    P[PreparedTask] --> R[TaskRuntime]
    R --> REG[TaskExecutorRegistry]
    REG --> DET[DeterministicTaskExecutor]
    REG --> CON[ConnectorTaskExecutor]
    REG --> CUS[BusinessActivityExecutor]
    DET --> PURE[Pure verified output]
    CON --> TG[IToolGateway]
    CUS --> SDK[Registered typed SDK handler]
    PURE --> J[StepCommitter]
    TG --> J
    SDK --> J
```

Executor sketch:

```csharp
public interface ITaskExecutor
{
    IReadOnlySet<TaskKind> SupportedKinds { get; }

    Task<Result<TaskOutput>> ExecuteAsync(
        PreparedTask task,
        CancellationToken ct);
}
```

Actual registry/contract can retain a one-kind property or keyed registration if simpler. Do not change the existing output union or TaskKind values simply to fit the sketch.

Rules:

- Resolve exact pinned TaskKind; validate registry for duplicate/ambiguous keys at startup.
- Registry lookup should not scan assemblies or enumerate all executors every invocation. Build immutable metadata/keys once; resolve scoped executor instances per activity. Do not cache scoped executors in singleton dictionary. Use FrozenDictionary only if available on pinned SDK and useful.
- Pure Rule/Decision/Transform/Validation run outside transaction and return bounded JSON to journal. Persist artifact + receipt + cursor atomically.
- HTTP, MCP, RegisteredTool use the governed Tool Gateway for permit, authority, confirmation and output ref. Do not allow arbitrary URL/credentials from authored workflow.
- Custom task resolves typed read-only handler by exact HandlerKey and descriptor version/digest. Preserve input/output validation and release checks. Never turn custom task into arbitrary mutation execution.
- Declarative task definitions should be preferred for supported business rules, validations, transformations and connector operations. Custom C# modules should cover genuinely specialized logic.

Example conceptual YAML (not the existing DSL schema; only use schema supported by publisher):

```yaml
id: refund-eligibility
kind: rule
version: 1
spec:
  rules:
    - when: input.orderStatus != "completed"
      result: rejected
    - when: input.refundAmount > 5000000
      result: manual_review
  default: approved
```

Publish-time constraints: operation, connector, schema, adapter key and policy pin validated; runtime verifies actual immutable pin, live grant, inputs and output. No new DSL parser changes in this refactor.

Acceptance: existing pure task, HTTP/MCP tool, custom SDK and replay tests unchanged or stronger; adding a supported kind or adapter requires a focused registration and implementation, not modifying a growing switch in the central pipeline.

---

## 9. MAF runtime simplification

### ADR-04 — One agent runtime entry point

- Agent execution through [MafAgentRuntime](../../src/ExecutionPlane/Runtime.MAF/Runtime/MafAgentRuntime.cs),
  [MafAgentFactory](../../src/ExecutionPlane/Runtime.MAF/Sessions/MafAgentFactory.cs),
  [the MAF pipeline](../../src/ExecutionPlane/Runtime.MAF/Pipeline), and
  [scoped agent readers](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Agents).

Target structure:

```text
AgentActivities
  -> StepExecutionPipeline
    -> IAgentRuntime
      -> MafAgentRuntime
        -> IPinnedAgentExecutionReader
        -> IAgentContextReader / context assembly
        -> MafAgentFactory + MafChatPipeline
        -> GatewayChatClient -> IModelGateway
        -> MafFunctionMiddleware -> IToolGateway
```

```csharp
/// <summary>
/// Executes one pinned agent invocation within its activity authority.
/// </summary>
public interface IAgentRuntime
{
    Task<Result<AgentResult>> ExecuteAsync(
        AgentRequest request,
        CancellationToken ct);
}
```

Keep actual request/result semantics from source. The class can delegate to a concrete session runner/factory if needed for cohesion; do not make a giant class just to eliminate an interface.

Steps:

1. Inventory invoker responsibilities, DI lifetime, pipeline registration, current context/guardrails, slot handling, artifact storage and model policy. Identify existing methods reused by model gateway.
2. Move invoker orchestration into `MafAgentRuntime` or a concrete helper owned by it; preserve session construction and actual MAF APIs. Remove `IMafAgentInvoker` only when all wiring/tests migrated.
3. Keep pinned reader and context reader as module boundaries. Reuse immutable pinned data within invocation where safe; model gateway continues independent checks/reconstruction at its boundary.
4. Preserve explicit order: pinned execution -> input/policy check -> authorized context assembly -> MAF session -> model/tool dispatch -> output guardrails -> candidate result -> StepCommitter verifies release.
5. Use existing MAF pipeline/middleware where it already works. Do not introduce a custom general-purpose middleware framework. Additional guardrail stages need named responsibility, bounded latency, explicit order and documented outcome.
6. Retain model provider abstraction, not direct SDK bypass. `GatewayChatClient` bridges MAF IChatClient to model gateway; every metered call uses gateway.
7. Respect actual supported function flow: slot 0 validated intent; pinned read-only function invoked via tool gateway with admitted input; slot 1 grounded with confirmed receipt; distinct model call IDs/ledger. No additional tool permissions or unbounded function loop.
8. Context includes current knowledge ACL, memory from completed runs, conversation snapshot and evidence. Guardrails verify candidate; journal/finalizer decide accepted result. Treat retrieved content as data, not authorization.
9. Memory write remains existing finalizer transaction with CAS and live consent. Do not mutate conversation memory from middleware before run completion.

Advanced capabilities are extension design only: future grounding providers under `IAgentContextReader`, typed ordered guardrails, new agent evaluation module, A2A/durable delegation capability. Introduce them when functional requirements and tests exist; do not keep unused placeholder interfaces.

---

## 10. Model Gateway and FinOps

### ADR-05 — Models independent of MAF

- Metered inference through [ModelGateway](../../src/ExecutionPlane/Runtime.Models/Gateway/ModelGateway.cs),
  [GatewayChatClient](../../src/ExecutionPlane/Runtime.MAF/Pipeline/GatewayChatClient.cs),
  [IModelProvider](../../src/ExecutionPlane/Runtime.Models/Providers/IModelProvider.cs),
  [ProviderRouter](../../src/ExecutionPlane/Workers/Execution.Agent.Worker/Providers/ProviderRouter.cs),
  [pricing](../../src/ExecutionPlane/Runtime.Models/Pricing), [capacity](../../src/ExecutionPlane/Runtime.Models/Capacity),
  and [the PostgreSQL model store](../../src/ExecutionPlane/Runtime.Infrastructure/FinOps/PostgresModelCallStore.cs).

Target:

- `Runtime.Models`: gateway orchestration, provider protocol/registry, quote/capacity logic that is not persistence-specific.
- `Runtime.Infrastructure/FinOps`: Postgres call store, pinned price retrieval, budget reservation/settlement and ledger transactions.
- `Runtime.MAF`: MAF-specific IChatClient bridge and session/pipeline only.
- Provider adapters may stay in Agent Worker temporarily if they are host composition; eventually move framework-neutral adapters to Models with correct dependency boundaries.

Extract in a small behavior-preserving move first. Fix project references, namespaces, DI and test fixtures; do not alter model call identity/slot/fingerprint/wire-input rules. Keep verification of pinned provider, pricing, entitlement, credentials and policy.

### 10.1 Merge provider contracts, not phases

The baseline router implemented separate client and preflight interfaces. The current `IModelProvider` makes preparation and live preflight mandatory. [Legacy provider interfaces](legacy-execution-plane/README.md)

```csharp
public interface IModelProvider
{
    Task<Result<PreparedModelCall>> PrepareAsync(
        ModelCallRequest request,
        CancellationToken ct);

    Task<ModelProviderOutcome> SendAsync(
        PreparedModelCall call,
        ModelDispatchPermit permit,
        CancellationToken ct);
}
```

Illustrative names only; adapt to existing provider routing, credential binding and live preflight signatures. If preflight is in two stages, the interface must expose both or preserve both via the provider's internal required lifecycle. PrepareAsync does not grant permission to send. SendAsync checks exact committed permit identity/fence/fingerprint and performs current mandatory live preflight just before I/O. Never persist secrets into permit or Temporal history.

The provider result must explicitly classify outcome and usage certainty. Do not use Result<T> alone if it would erase unknown liability. Prohibit transport retry/automatic fallback to a different provider unless current approved send protocol handles it and retains exact pin.

### 10.2 Model execution protocol

```mermaid
sequenceDiagram
    participant G as ModelGateway
    participant S as PostgresModelCallStore
    participant P as IModelProvider
    G->>S: Validate/read exact receipt
    alt Valid confirmed replay
        S-->>G: Return recorded result
    else Eligible new dispatch
        G->>P: Required preflight/prepare
        G->>G: Quote + local capacity lease
        G->>S: Claim permit + reserve budget + ledger transaction
        S-->>G: Exact committed permit
        G->>P: Live preflight + send once outside transaction
        P-->>G: Confirmed / definitely not sent / unknown
        G->>S: Confirm-settle / abort-release / retain liability
    end
```

The exact placement of receipt read, quote, capacity and preflight follows current source and protocol; this diagram is a logical view. Do not reorder security/accounting operations where doing so changes guarantees.

- Recorded replay verifies identity and fingerprint; unknown or dispatching without proof never causes automatic resend.
- Claim and reserve atomic, durable and scoped; provider invocation outside DB transaction.
- Capacity lease scoped and released on all appropriate paths; it is not budget.
- Known provider usage and price pins settle exactly once by current accounting semantics.
- Only definitively not-sent failure permits the existing abort/release transition. Ambiguous outcome retains hold/liability and triggers review/reconciliation.
- A provider response does not itself authorize user-visible accepted agent output; later guardrails and step release still run.
- Use existing live policy and provider flag checks. Do not cache current entitlement or secrets beyond approved lifecycle.

### 10.3 Rename capacity & quote concerns

Prefer `IModelQuotePlanner` / `PinnedModelQuotePlanner` because existing planner computes a route-bounded quote from exact deployment/model/price pins and token limit. Keep existing quote/digest and money precision; no floating-point cost rounding changes. If rename offers no benefit relative to compatibility cost, retain the existing name.

Rename `IExecutionCapacityLimiter` to `IModelCapacityLimiter` and `LocalCapacityLimiter` to `LocalModelCapacityLimiter`. Existing capacity is host/project-local; preserve behavior. Global quota is a separate measured phase, not required for this rename.

Tests: provider with missing preflight cannot be registered; pin/credential change before send fails closed; successful receipt replay sends zero times; known failure vs unknown liability; concurrent claim/reserve; receipt integrity and cost ledger; agent slot 0/1 distinct identities.

---

## 11. Tool Gateway and external call primitives

### ADR-06 — Share vocabulary only; separate state machines

- Governed calls through [IToolInvoker](../../src/ExecutionPlane/Runtime.Abstractions/Tools/IToolInvoker.cs),
  [ToolInvoker](../../src/ExecutionPlane/Runtime.Tools/Gateway/ToolInvoker.cs),
  [prepared adapter contracts](../../src/ExecutionPlane/Runtime.Tools/Adapters),
  [connector registration](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/Connectors/ConnectorRegistration.cs), and
  [transaction-bound tool authority and receipts](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls).

Rename to `IToolGateway` / `ToolGateway`; preserve separate `InvokeTaskAsync` and `InvokeFunctionAsync` methods, signatures, scoped authority and mutation policy. Agent function path remains read-only. Keep internal keyed `IToolAdapter` and adapter-specific prepared transport.

Move gateway orchestration and pure adapter/policy coordination to `Runtime.Tools` only after transactional authority/store seams are clear. ToolCallStore and SQL authority remain in Infrastructure. If a new internal tool store port is truly needed to enforce dependencies, keep it narrow and explicitly express claim/fence/confirm, not CRUD.

Suggested shared primitives **only if they align with existing models**:

```csharp
public enum ExternalCallOutcomeKind
{
    Confirmed,
    DefinitelyNotSent,
    Unknown
}
```

```csharp
public sealed record DispatchIdentity(
    Guid InvocationId,
    Guid CallId,
    long Fence,
    string RequestFingerprint);
```

Existing tool action identity may not use the same CallId type as model slot IDs. Do not migrate persisted data to this illustrative DTO. Reuse vocabulary and validated identity helpers where appropriate; retain domain-specific IDs, states, errors and receipt types.

| ModelCallStore | ToolCallStore |
|---|---|
| Token usage, budget reserve, price pins, usage ledger, settlement and uncertain liability | Approved mutation edge/input, connector authority, side-effect receipt, output artifact, uncertain outcome |
| Model-specific replay and slot identity | Tool action identity and exact input fingerprint |

**Do not merge the stores into `IActionReceiptStore` or a generic external call workflow.** Common protocol shape does not imply equal transactions. A durable send-once permit guards the platform's dispatch; it cannot guarantee exactly-once side effects in arbitrary external systems.

Acceptance: same governed task and read-only function paths; no send without committed permit/current authority; exact mutation input/approval; artifact and receipt atomic on confirm; replay zero sends; unknown preserved; no unauthorized credential or broadening of policy.

---

## 12. Runtime optimization — evidence before changes

### 12.1 Instrumentation baseline

Before optimizing, capture same build configuration, hardware, PostgreSQL/Temporal versions, worker grants, queue configuration, dataset and model mocks. Record reproducible load profile and measurement method. Avoid logging raw payloads.

| Metric | Required interpretation |
|---|---|
| Execution throughput; p50/p95/p99 run and step latency | Separate pure, connector, agent, parallel and approval workloads. |
| Database round trips and query latency per step | Count actual queries/transactions (not logical methods); profile hot paths. |
| Connection pool usage/waits, lock wait time/deadlock count, transaction duration | Identify budget/lease/run/outbox contention. |
| Temporal schedule-to-start by queue, pending tasks, history size and replay latency | Validate queue isolation after host merge. |
| Active model calls, local capacity waits, quota errors | Per host/provider/model, with controlled dimension cardinality. |
| Budget reserve, settlement, open liability, replay count | Accounting correctness, not just latency. |
| Unknown outcome/reconciliation rates by category | Do not improve latency by hiding uncertain states. |

Do not set arbitrary performance claims or universal thresholds without a baseline. Phase 6 must publish a table comparing baseline vs target, configuration, p95/p99, throughput and any tradeoffs. Correctness regressions block release.

### 12.2 PostgreSQL hot paths

Potential areas (verify actual queries and plans first):

- Immutable published plan and pinned pricing already cacheable; reuse existing verified snapshot cache. Key by project/scope, deployment/version and digest. Do not cache live grants or revocation. Bound memory and evict/dispose safely.
- Avoid duplicate input JSON materialization within invocation only after verifying identical artifact identity, bytes, scope and lineage. Maintain independent live checks at each authority boundary.
- Batch join/receipt reads where existing batch mechanism can be reused; avoid N+1. Apply index/EXPLAIN analysis to actual schema and workloads.
- Profile activity lease heartbeat, run lock, project-policy lock, budget lock, conversation CAS and outbox claim. Keep lock ordering and short transactions; retry only explicitly safe DB operations using existing policies.
- Outbox batch claim with bounded independent-project delivery where compatible with predecessor order and fence rules. Never parallelize a run's ordered commands accidentally.
- Do not hold DB transaction/connection over network provider call. Reuse pool/clients appropriately without sharing activity scope.
- Prefer repository's existing raw SQL/EF patterns and migration rules. Do not introduce repository wrappers or DDL changes without measured need.

### 12.3 Capacity and scaling

Current local capacity is per Agent Worker process. With 4 replicas × 50 local model slots, the theoretical local upper bound is 200 simultaneous calls, not a provider/global guarantee.

| Layer | Purpose | Initial implementation |
|---|---|---|
| Worker-local | CPU/memory/socket/DB pool and local concurrency | Existing LocalModelCapacityLimiter; queue/worker slots |
| Project-local / distributed | Fairness, limit noisy neighbors across replicas | Measure current host/project limits; design distributed when needed |
| Provider/model | Concurrency, request and token quota | Explicit provider-scoped admission and rate limiting where measured |
| Budget | Cost limit and reserve/settle | Existing authoritative budget protocol; separate from capacity |

Distributed leased capacity via PostgreSQL is a candidate if global quotas require it: lease+fence/expiry, bounded acquire, owner cleanup, consistent ordering and fair scheduling. First validate whether contention warrants it. Do not reuse an activity lease as a provider quota lease. No Redis unless measured/approved.

Worker merge load test: burst slow HTTP tasks while workflow/control tasks progress; compare schedule-to-start, heartbeats and DB pool pressure. Verify per-poller slot isolation and shutdown under assignment changes.

### 12.4 Temporal history management

Pass bounded artifact references instead of unnecessarily large JSON history payloads where existing wire compatibility permits; preserve actual plan payload contracts for active histories. Monitor history size/count, replay, activity schedule-to-start and payload size.

Do not implement Continue-As-New in this refactor. Current authority binds exact `temporal_run_id`; Continue-As-New requires a separately designed durable mapping/lease handoff, replay/notification/approval tests and migration strategy.

---

## 13. Temporal compatibility and rollout

**Mandatory for worker changes and renames.**

1. Inventory every workflow/activity name, queue naming function, namespace, payload serializer, workflow ID, activity ID, memo, Signal/Update name and stable command ID; record a baseline artifact or regression test.
2. Preserve registered `wionagent.dynamic-workflow.v4`, `wionagent.load-plan.v1` and all other current names explicitly using the actual Temporal SDK registration APIs in the pinned package. Avoid assumption that CLR names are not serialized. Preserve plan version `dag-v5`.
3. Do not change emitted command order, branch ordering, timer behavior, durable wait behavior or deterministic inputs for existing histories. Preserve timeout/retry behavior and cancellation semantics.
4. Capture historical workflows including fan-out, approval, retry, cancellation and in-progress cases. Run the repository's SDK WorkflowReplayer tests against old histories after renames/host composition changes.
5. If behavior cannot be replay-compatible, do not deploy as a refactor. Propose explicit compatible version/routing/patch strategy using the pinned SDK and deployment system; protect existing runs.
6. Roll back safely using former host topology and unchanged queue names when verified compatible. Do not roll back binary that cannot read newer persisted schemas or replay newer histories; any schema/wire change needs separate compatibility plan.
7. Validate Control Plane admission and dispatch can operate with old/new execution host combinations intended in deployment. Preserve exact plan pin and existing accepted-output read behavior.

---

## 14. Ordered implementation plan and exit gates

Do not run phases in parallel on overlapping contracts. Mark each as Planned / In Progress / Verified / Blocked in PR descriptions. All phases require baseline tests and naming/formatting compliance.

### Phase 0 — Baseline inventory and repository instructions

**Goal:** create reliable before-state and impose formatting for future work.

Tasks:
1. Read root/nested AGENTS.md; merge §3.1 block into root AGENTS.md without deleting existing instructions.
2. Record solution project/reference graph, runtime contract usages, DI/lifetimes/keys, host registrations, public SDK contracts, schema/transaction invariants and active queue/types.
3. Locate existing baseline tests in §15. Run restore/build/integration baseline using documented commands. Report unavailable services/test failures, not false success.
4. Record baseline performance metrics if fixture permits; otherwise prepare workload/test harness and measure before Phase 6.
5. Record rename/merge/remove decisions with observed evidence. Tag names/durable identities and existing error classifications.

Exit: baseline recorded, AGENTS rules installed, no runtime changes. Any failing baseline must be reported and resolved/isolated before claiming regression-free changes.

### Phase 1 — Contract cleanup (P0)

Tasks:
1. Audit 16 unwired contracts; classify delete/move/defer/retain. Remove only confirmed safe contracts and registrations.
2. Complete `IWorkflowEngine` from concrete reality; migrate dispatcher dependency; preserve notification identity and exact admission.
3. Complete `IPublishedExecutionReader` bound-run contract; migrate consumers that only need reads.
4. Migrate low-risk name candidates at internal boundaries with mechanical changes and explicit registration-name protection.
5. Preserve public compatibility; avoid unused ports replacing deleted ones.

Exit: reference graph and DI validated; dispatcher tests fake engine and full Temporal notification scenario; old history replay; no permission/order/terminal change. List exact removed/retained contracts and reasons.

### Phase 2 — Worker consolidation (P1)

Tasks:
1. Add workflow/control registrations to Task Worker with queue isolation and capacity controls; preserve `task` grant.
2. Reuse appropriate shared Temporal host/client and assignment discovery without singleton scope leakage.
3. Keep existing Workflow Worker deployment until old/new compatibility and shutdown verified.
4. Update readiness/metrics, CI, deploy manifests, local/test scripts and roll-back procedure; then remove old host from active deployment.
5. Do not co-host dispatcher without explicit deployment-count decision.

Exit: two execution worker types plus dispatcher; no queue/type/ID change; approval, parallel recovery and in-progress replay verified; saturation test reports workflow/control latency; task/agent/dispatch grants unchanged.

### Phase 3 — Execution lifecycle and authority (P1)

Tasks:
1. Characterize bind/trace/heartbeat/release and live transaction checks. Introduce ActivityExecutionContext; migrate IRunTraceContext consumers; remove obsolete interface only after verified.
2. Rename/refactor preparation and journal in-place first. Separate orchestration from SQL; move pure pieces to Core only where dependency direction allows.
3. Apply common StepExecutionPipeline only to eligible task/agent/switch lifecycle. Preserve all special cases.
4. Keep transaction owner, lock ordering, approval/join/map/finalizer and live release policy.
5. Update artifact and capability policy names only if semantics preserved.

Exit: all INV-01…20 applicable tests; fail/replay/cancel/unknown/cross-tenant tests; no duplicated side effects, cost settlement or graph transitions; Core project has no infrastructure dependencies if introduced.

### Phase 4 — Task and MAF runtime (P1)

Tasks:
1. Audit ITaskRuntime; simplify only if caller dependency direction/test seams allow.
2. Preserve executor registry, keyed custom/business/connector semantics; validate registration/lifetimes.
3. Fold IMafAgentInvoker into MafAgentRuntime/concrete helper; keep one IAgentRuntime entry.
4. Retain existing pinned context, guardrail pipeline, read-only function slots and memory finalization.
5. Update tests and docs with current agent/task flows.

Exit: deterministic/custom/connector and advanced-agent scenarios pass; no direct external inference outside IModelGateway; function slot receipts/ACL/accounting unchanged; fewer unnecessary delegations.

### Phase 5 — Model and tool boundaries (P1)

Tasks:
1. Extract framework-neutral ModelGateway/quote/capacity to Runtime.Models (folder first if needed).
2. Merge provider client+preflight contracts with mandatory preflight; preserve exact route and live credential verification before send.
3. Separate tool orchestration into Runtime.Tools where safe; keep persistence/authority transaction-bound, SDK adapter compatibility.
4. Rename IToolInvoker/quote/capacity/related classes as decided. Keep separate model/tool call stores; share only proven primitives.
5. Add dependency architecture tests and DI registration checks.

Exit: no MAF dependency from model/tool modules; no optional preflight path; no change to unknown outcome liability or mutation approval; integration tests of model/tool receipt, replay, credentials, cost and route pins.

### Phase 6 — Performance and scaling (P1, measurement-driven)

Tasks:
1. Measure baseline workloads from §12 and compare target; record reproducible config/results.
2. Focus on actually measured round-trip, lock, queue, pool, repeated immutable reads or capacity hotspot.
3. Optimize one hotspot per change; verify invariant suite and compare before/after.
4. Consider distributed quota only if local aggregate limits insufficient for provider/project requirements. Present ADR before implementation.

Exit: measured regression/improvement table, documented tradeoffs; no unverified numeric claims; no correctness/security regressions.

### Phase 7 — Documentation and future extension readiness (P2)

Tasks:
1. Refresh onboarding, architecture, related root/nested AGENTS and diagrams with actual paths/names/deployables, not speculative names.
2. Ensure independent Execution Plane test runner and instructions still work without CP API host. Publish compatible migration/rollback notes.
3. Document adding a declarative task executor, model provider, tool adapter, agent context/guardrail stage. Show one representative refund workflow trace.
4. Document A2A, evaluation, distributed limits and Continue-As-New as future work with decision triggers, no placeholder implementation.

Exit: current docs match source; reviewers can trace admission -> dispatch -> task/agent -> model/tool -> step commit -> finish; no obsolete contracts/docs; style rules installed for subsequent work.

---

## 15. Acceptance test matrix

Start from existing tests listed in onboarding (validate filenames in repository):

| Existing scenario | Main preserved guarantees |
|---|---|
| TemporalNotificationTests | Dispatcher offline, competing leases, Signal/Update, replay and approval; exact mapped run. |
| ParallelRecoveryTests | Fan-out, replacing workflow host, branch receipt and join. |
| AuthorityAndReceiptTests | Wrong queue/project, stale fence, invalid input lineage and receipt. |
| DeclarativePureTaskTests | Pure output atomicity, revoke/cancel before release, post-commit retry. |
| HttpToolGatewayTests | HTTP permit, live credential rotation, release/mutation authority. |
| AdvancedAgentTests | Grounding/context ACL, function slots and no duplicate second model call. |

Add or strengthen tests where missing:

| Test category | Cases | Relevant phases |
|---|---|---|
| Architecture | Allowed project refs, no cyclic deps, no SQL in Core, no PostgreSQL dependency in MAF, no ControlPlane.Api reference from execution runtime, no model/tool -> MAF | 0, 3, 5 |
| DI/registrations | All executor kinds and provider keys unique/valid; required preflight; scoped dependencies never captured by singleton; credentials by host | 1, 2, 4, 5 |
| Outbox | Concurrent claims, predecessor ordering, lease expiry/fence, missing admission, already-started memo mismatch, ACK-before-bind and bind-before-ACK | 1, 2 |
| Replay | Historical workflow/activity type names, old histories across CLR rename/host migration; approval update IDs/cancel; no duplicate external calls | 1–5 |
| Activity | Wrong metadata/scope, revoked credential, stale fence, two activities context isolated, cleanup/heartbeat under cancellation | 2, 3 |
| Step lifecycle | Prepare/execute/commit fault injection, replay with exact receipt, wrong fingerprint, atomic pure output, parallel unknown precedence | 3, 4 |
| Approval & finalizer | DB deadline race, operator decision vs timeout/cancel, live release, accepted output only, memory consent/CAS conflict | 2, 3, 4 |
| Model FinOps | Concurrent reserve/claim, confirmed replay, known-not-sent release, unknown retained, one settlement, route/price/slot pin and stale permit | 4, 5 |
| Tool | Mutation without exact approved input rejected; confirmed artifact/receipt atomic; credential revoke before send; ambiguous outcome no resend; read-only function enforced | 4, 5 |
| Terminal projection | Closed Temporal with incomplete DB result -> existing needs_reconciliation; projection lease and exact observed run | 1, 2 |
| Load & resilience | Slow HTTP burst, multi-replica agent workload, worker assignment replacement and graceful shutdown, lock/query metrics | 2, 6 |
| C# format | Added/modified multiline summaries, signature layout, repository format/analyzer checks, AGENTS rule verified | All |

### 15.1 Commands (from onboarding; adapt paths/filters to actual repository)

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore
CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh \
  --filter FullyQualifiedName~TemporalNotificationTests
```

Run targeted scenario filters for changed boundaries; run the full integration suite with repository runner per README before release. Runner supplies independent PostgreSQL/Temporal, mock model and test connector. Never silently skip required integration or replay tests because local infra is unavailable. Record command, exit code, failures, unavailable environment and follow-up.

### 15.2 Release checklist

- [ ] Contract audit and actual dependency graph captured.
- [ ] All applicable invariants mapped to tests and passed.
- [ ] Old histories replay with new registrations; queue/IDs unchanged.
- [ ] Worker deployment and rollback verified.
- [ ] Authority, mutation, budget and unknown outcome behavior unchanged.
- [ ] All changes to schema/wire/public SDK explicitly reviewed if needed.
- [ ] Formatting and multiline summaries compliant.
- [ ] Documentation reflects verified source and independent test instructions.
- [ ] Baseline/target performance and caveats reported.

---

## 16. Codex prompts by phase

Use one prompt at a time. Attach this file and point Codex to the current repository. Replace placeholder paths as necessary.

### Master prompt — always include

```text
You are working on WionAgent Execution Plane (.NET, Temporal, PostgreSQL,
Microsoft Agent Framework). Read repository root and nested AGENTS.md,
WIONAGENT-EXECUTION-PLANE-REFACTOR.md, relevant onboarding and source.
Implement only the phase requested below.

First audit actual paths, contracts, DI lifetimes, caller graph, transaction
ownership, stable Temporal registrations/identities and existing tests.
Report discrepancies from the refactoring spec. Do not blindly copy sketches.

Preserve every applicable invariant INV-01 through INV-20. PostgreSQL is
authoritative business state; Temporal is durable orchestration.
Preserve exact pin/lease/fence, tenant boundaries, approval/mutation,
send-once permit/replay, unknown outcome, budget/ledger, atomic step commit,
terminal reconciliation and history replay.

Apply section 3 C# rules to all new or changed code. XML summaries MUST
have opening tag, description and closing tag on separate lines.
Use the canonical primary-constructor/signature/await/guard formatting.
No unrelated refactors or mass formatting.

Before coding: list exact planned file changes and impacted invariants.
Implement minimal behavior-preserving changes and focused regression tests.
Run build, relevant integration/replay tests and style checks.
Report observed results (or blocked checks), changed files, interface decisions,
compatibility, risks and rollback. Stop on unresolved invariant conflict.
```

### Prompt 0 — Audit and coding rules

```text
Phase 0 only. Audit current Execution Plane and solution references.
Merge the copy-ready C# convention from section 3 into root AGENTS.md,
preserving existing directives and reviewing nested instructions.
Inventory the 16 unwired interfaces, active contracts, implementations,
callers/DI registration, explicit Temporal wire names, stable identity and
transaction boundaries. Do not delete or rename runtime code yet.
Run baseline build and feasible integration/replay tests. Produce the
baseline and a phase-by-phase concrete file plan with discrepancies.
```

### Prompt 1 — Contract cleanup

```text
Phase 1 only. Use verified Phase 0 audit. Remove only truly unused internal
contracts; retain or deprecate external/public consumers as appropriate.
Complete IWorkflowEngine with the real NotifyApprovalAsync contract and
migrate dispatcher off its concrete engine dependency without losing
admission/command/mapped-run semantics. Complete the trusted read-for-run
published execution API where justified. Keep runtime behavior.
Run notification/authority/replay tests. List each removed/retained/renamed
interface and evidence, not just totals.
```

### Prompt 2 — Worker consolidation

```text
Phase 2 only. Merge Execution.Workflow.Worker capabilities into
Execution.Task.Worker; keep Execution.Agent.Worker and DurableDispatch.Worker.
Keep all existing queue families, names, workflow/activity registrations,
identity derivations, grants and activity retries. Maintain separate slots
for workflow/control and task activity workloads; no task starvation.
Update deployment/testing configuration with staged rollout and rollback.
Test old histories, approval, parallel recovery, assignment changes,
graceful shutdown and saturation. Do not co-host dispatcher.
```

### Prompt 3 — Step lifecycle and activity authority

```text
Phase 3 only. Characterize existing behavior first. Replace trace accessor
with immutable bound activity context while retaining live transaction-level
authorization, fence checks, heartbeat and cleanup. Simplify eligible
task/agent/switch orchestration into a common step lifecycle. Preparation and
commit transactions stay separate; do not move SQL to pure Core. Preserve
pure artifact/receipt/cursor atomicity, specialized join/map/approval/finalizer,
error/unknown/cancel outcomes and lock order. Add fault-injection and replay
tests for prepare/commit, stale fences and revocation.
```

### Prompt 4 — Task and agent runtime

```text
Phase 4 only. Keep real ITaskExecutor/SDK extension points. Remove ITaskRuntime
only if dependency direction and test requirements allow; otherwise retain
with recorded reason. Validate immutable registry metadata and scoped
executor resolution. Fold IMafAgentInvoker into MafAgentRuntime or a concrete
helper. Preserve MAF session, exact pins, context ACL, grounding, guardrails,
function slots, model gateway and finalizer memory CAS. No A2A or new features.
Run deterministic, HTTP/MCP/custom and advanced-agent regression tests.
```

### Prompt 5 — Model and tool boundary

```text
Phase 5 only. Extract framework-neutral ModelGateway into Runtime.Models
and tool orchestration into Runtime.Tools where dependency analysis permits.
Merge IModelProviderClient and IModelProviderPreflight into mandatory provider
protocol without changing prepare/claim/live preflight/send/confirm ordering.
Preserve exact committed permit, provider pin/credential checks, replay,
budget reserve/settle, unknown liability and tool mutation approval.
Model and tool call stores remain separate. Add architecture/DI tests.
Run receipt/provider rotation/advanced-agent/FinOps tests.
```

### Prompt 6 — Performance

```text
Phase 6 only. Measure reproducible baseline versus refactored target.
Inspect query counts, lock/transaction waits, pool pressure, per-queue
schedule-to-start, throughput/p95/p99, model capacity and settlement accuracy.
Optimize one measured bottleneck at a time, preserving live checks and
transaction guarantees. Reuse existing immutable cache and batch join.
No Redis, distributed service or schema changes without evidence and review.
Publish before/after numbers, workload, hardware/config and caveats.
```

### Prompt 7 — Verify and document

```text
Phase 7 only. Update onboarding/architecture/AGENTS and independent test
instructions to verified source. Include actual dependency graph, worker
topology, active contracts, external-call protocol and a refund workflow
trace. Document extension points and future A2A/Continue-As-New decisions
without implementing placeholders. Run complete release gates; report
remaining risks, blocked tests and rollback compatibility.
```

### Required report after each Codex task

```markdown
## Phase N — Result
- Status: Verified / Partial / Blocked
- Source discrepancies:
- Changes and files:
- Contract changes: retained / renamed / merged / removed
- Invariants affected and how they are preserved:
- Wire/history/public compatibility:
- Tests executed (command + result):
- Tests not executed and why:
- Formatting/AGENTS compliance:
- Performance evidence (if applicable):
- Deployment/rollback:
- Remaining risks, choices and next phase:
```

---

## 17. Decision summary

| Decision | Default target |
|---|---|
| Deployables | Two execution worker types + separate dispatcher (three deployables). |
| Workflow orchestration | Existing Temporal compiled-plan interpreter; preserve history and wire. |
| Runtime architecture | Narrow ports, concrete internal helpers, responsibility-based modules. |
| Persistence | PostgreSQL authoritative; preserve explicit transactions, scoped reads, lock ordering. |
| Agent | One IAgentRuntime; MAF session/guardrail/context helpers; read-only functions. |
| Task | Real ITaskExecutor extension; declarative-first with typed SDK for custom. |
| Model | Independent model gateway; mandatory preflight provider protocol and FinOps store. |
| Tool | Independent governed gateway; separate tool receipt/authority. |
| Scale | Queue isolation, local capacity and evidence-driven distributed quota. |
| Maintainability | Verified dead-contract cleanup, accurate names, explicit lifetimes and consistent C# formatting. |

### Decisions to confirm in repository implementation

- The specification defaults to retaining a separate dispatcher. If the product requires exactly two deployed processes **including dispatcher**, obtain explicit co-hosting agreement and a security/isolation plan.
- New modules Runtime.Core/Models/Tools are intended ownership boundaries, not mandatory immediate project creation. Choose folder vs project based on actual dependencies and evidence.
- Public API removals, schema changes, durable wire changes, incompatible history migrations, or expanded permissions require separate review.
- Proposed C# signatures and diagrams are scaffolding derived from onboarding, not compiled or verified production code. Use actual source compatibility.
- Performance issues are potential hotspots except facts explicitly listed in onboarding; establish measured baseline before claiming optimization.

**Recommended first task:** run Prompt 0, commit the AGENTS.md style section and baseline inventory, then proceed with Phase 1. No other code changes until baseline is known.

## Target execution flow sau refactor

### Từ admission đến kết quả terminal

PostgreSQL giữ trạng thái có thẩm quyền. Temporal lập lịch activity theo plan
`dag-v5` đã ghim. Task Worker chạy task và workflow/control activity. Agent
Worker chạy agent activity.

```mermaid
sequenceDiagram
    participant CP as Control Plane
    participant DB as PostgreSQL
    participant D as Durable Dispatch
    participant T as Temporal
    participant W as Task hoặc Agent Worker

    CP->>DB: Commit run, input artifact và outbox start
    DB-->>CP: Admission đã commit
    D->>DB: Claim outbox bằng lease và fence
    D->>T: Start hoặc phục hồi workflow theo Workflow ID

    par Dispatcher ACK
        T-->>D: Temporal Run ID
        D->>DB: ACK theo outbox fence, đối chiếu Temporal Run ID
    and Temporal thực thi plan
        T->>W: Load plan qua Task Worker
        W->>DB: Bind lease và đọc plan đã admit
        W-->>T: CompiledWorkflowPlan đã ghim
        Note over DB,W: Activity có thể bind trước ACK.<br/>Cả hai phải khớp cùng Temporal Run ID.

        loop Theo plan cho đến node kết thúc hoặc lỗi
            alt Task, agent hoặc switch
                T->>W: Schedule activity theo route và queue của node
                W->>DB: Bind đúng activity attempt và prepare step
                alt Có receipt khớp đã commit
                    W-->>T: Replay kết quả đã ghi
                else Cần thực thi
                    W->>W: Chạy task runtime, agent pipeline hoặc điều kiện switch
                    W->>DB: Xác minh kết quả và commit step cùng tiến độ graph
                    W-->>T: StepResult đã commit
                end
            else Approval, map hoặc join
                T->>W: Schedule control activity qua Task Worker
                W->>DB: Kiểm tra quyết định hoặc receipt nguồn
                W-->>T: Trả trạng thái gate hoặc kết quả control step
            end
        end

        alt Đến node kết thúc
            T->>W: Finalize qua Task Worker
            W->>DB: Bind, xác minh output nguồn và commit accepted output
            W-->>T: WorkflowExecutionResult
            T->>T: Kết thúc workflow với kết quả activity
        else Step failed hoặc cần đối soát
            T->>T: Kết thúc workflow với trạng thái step đã ghi
        end
    end
```

Temporal đợi các member trong fork trước khi lập lịch join. Join xác minh
receipt của các member từ PostgreSQL. Với approval, workflow đợi timer hoặc
thông báo rồi chạy resolve activity để đọc quyết định đã commit. Khi hoàn tất,
finalizer ghi end receipt, accepted output và cập nhật conversation memory
nếu thỏa consent và CAS trong cùng giao dịch. Durable Dispatch dùng trạng thái
Temporal để đối chiếu các run PostgreSQL còn active sau khi execution đã đóng.
[Workflow](../../src/ExecutionPlane/Runtime.Temporal/Workflows/DynamicWorkflow.cs) ·
[Approval wait](../../src/ExecutionPlane/Runtime.Temporal/Workflows/ApprovalWait.cs) ·
[Step pipeline](../../src/ExecutionPlane/Runtime.Core/Execution/StepExecutionPipeline.cs) ·
[Finalizer](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Finalization/DynamicRunFinalizer.cs) ·
[Terminal projection](../../src/ExecutionPlane/Runtime.Infrastructure/Outbox/PostgresOutbox.Projection.cs)

### Model call trong agent activity

```mermaid
sequenceDiagram
    participant A as MAF pipeline
    participant G as Model Gateway
    participant DB as PostgreSQL
    participant R as Provider Router
    participant P as Model Provider

    A->>G: Gọi model với input, route và slot đã ghim
    G->>DB: Xác minh scope, input, policy và đọc receipt
    alt Tìm thấy receipt
        G-->>A: Replay hoặc trả lỗi theo fingerprint và trạng thái receipt
    else Chưa có receipt
        G->>R: Prepare kiểm tra provider và credential
        G->>DB: Đọc quote theo price pin
        G->>G: Lấy capacity
        G->>DB: Recheck policy rồi claim, reserve và ghi ledger
        alt Claim trả receipt đã có hoặc từ chối
            G-->>A: Replay hoặc trả lỗi từ chối
        else Commit permit mới
            G->>DB: Kiểm tra lại policy và context nếu áp dụng
            G->>R: Live preflight với đúng permit và credential hiện hành
            alt Dừng trước khi gọi send
                G->>DB: Abort permit và giải phóng khoản dự phòng
                G-->>A: Trả lỗi
            else Bắt đầu send
                G->>R: SendAsync với đúng permit
                R->>P: Gửi một lần ngoài giao dịch SQL
                alt Có kết quả và ghi receipt thành công
                    P-->>R: Kết quả và usage nếu có
                    R-->>G: Candidate và usage
                    G->>DB: Ghi receipt, settle usage đã biết hoặc giữ pending
                    G-->>A: Trả kết quả hoặc lỗi candidate
                else Gửi hoặc ghi receipt có kết quả chưa rõ
                    G->>DB: Ghi unknown nếu receipt còn dispatching
                    G-->>A: Báo kết quả chưa rõ
                end
            end
        end
    end
```

Gateway chỉ claim khi prepare, quote, capacity và policy đều đạt. Receipt đang
dispatching hoặc unknown giữ khoản dự phòng chưa xác định để đối soát. MAF
áp dụng guardrails cho candidate, rồi journal kiểm tra artifact và receipt
tương ứng trước khi commit agent step.
[ModelGateway](../../src/ExecutionPlane/Runtime.Models/Gateway/ModelGateway.cs) ·
[ModelDispatch](../../src/ExecutionPlane/Runtime.Models/Gateway/ModelDispatch.cs) ·
[Model receipts](../../src/ExecutionPlane/Runtime.Infrastructure/FinOps/PostgresModelCallStore.cs) ·
[Kiểm tra candidate](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/StepOutputVerifier.cs)

### Tool call trong task hoặc agent activity

Task HTTP/MCP và agent function đi qua `IToolInvoker`. Với agent có function
đã ghim, pipeline kiểm tra intent ở **model slot 0**, gọi tool chỉ đọc và dùng
evidence từ receipt đã confirm cho **model slot 1**.

```mermaid
sequenceDiagram
    participant C as Task Runtime hoặc MAF
    participant G as Tool Invoker
    participant DB as PostgreSQL
    participant X as HTTP hoặc MCP connector

    C->>G: Gọi với task đã prepare hoặc function chỉ đọc đã ghim
    G->>G: Chuẩn bị adapter theo pin
    G->>DB: Claim theo lease, input, route và approval nếu là mutation
    alt Có receipt hoặc claim bị từ chối
        G-->>C: Replay receipt, báo unknown hoặc trả lỗi claim
    else Commit permit mới
        G->>DB: Kiểm tra lại quyền hiện hành trước I/O
        opt Được phép dispatch
            G->>X: Gọi tool với action key ổn định ngoài giao dịch SQL
            X-->>G: Kết quả connector
            G->>DB: Kiểm tra lại authority rồi xác nhận receipt cùng artifact
        end
        alt Confirm thành công
            G-->>C: Trả artifact đã confirm
        else Kết quả chưa xác định sau claim
            G->>DB: Ghi unknown nếu có thể để đối soát
            G-->>C: Báo kết quả chưa rõ
        end
    end
```

Tool replay đối chiếu identity và fingerprint trước khi trả receipt. Receipt
còn dispatching cũng được xử lý theo đường đối soát. Model và tool có store
riêng cho từng loại receipt.
[ToolInvoker](../../src/ExecutionPlane/Runtime.Tools/Gateway/ToolInvoker.cs) ·
[Tool receipts](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/ToolCallStore.cs) ·
[Agent function và hai model slot](../../src/ExecutionPlane/Runtime.MAF/Pipeline/Middleware/MafChatGuardrailMiddleware.cs)
