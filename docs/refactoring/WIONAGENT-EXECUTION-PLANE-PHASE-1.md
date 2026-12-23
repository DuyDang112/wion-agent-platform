# Execution Plane refactor — Phase 1 contract cleanup

Phase 1 follows the [baseline inventory](WIONAGENT-EXECUTION-PLANE-PHASE-0.md). It changes the dispatch composition and the nontransactional reads of published activity snapshots. Temporal workflow/activities, topology, published `dag-v5` plans, schema, RPC behavior and SQL writes keep their existing contracts.

## Dispatch and publication

- `IWorkflowEngine.NotifyApprovalAsync` now takes the real `ProjectScope`, run ID, `ApprovalNotice`, Signal/Update selector and cancellation token, and returns `Result<Unit>`. The existing Temporal implementation satisfies it directly. The public port keeps its existing members, including `SignalAsync`. An implementation that only supports the old members can still implement the interface. The new default returns an explicit unavailable result so the dispatcher cannot acknowledge an unsupported notification as delivered.
- The dispatcher starts each connected loop with a factory bound to one Temporal client. Each project cycle binds a DI scope before resolving `IWorkflowAdmissionReader` and creating its `IWorkflowEngine`. The same project-scoped admission reader is passed into the Temporal engine for exact admission rechecks. The production factory lives in the dispatcher composition root. The hosted service retains its existing public constructor.
- The dispatcher still uses the original outbox and projection stores, with separate delivery and projection leases. Start ACK uses the returned exact Temporal run ID. Notify and cancel ACKs confirm delivery using the existing claim, and terminal status comes from finalization or the separate observation path. RPC stays outside the store transactions. The Temporal engine source, its memo verification, notification command ID, mapped-run targeting, RPC classifications and cancellation behavior were preserved.
- Internal `IBoundPublishedExecutionReader` serves `DynamicPlanReader` and `PinnedAgentExecutionReader`. It uses their existing scoped PostgreSQL connection, checks live activity authority, and takes the admitted digest from the bound authorizer. The check runs even for a warmed snapshot cache. Plan loading still compares the exact committed `WorkflowStart`. The agent reader still verifies the node, prepared input, context ACL and immutable function pin. Their public constructors and error classifications are preserved. Transactional callers continue using the catalog overload on their existing connection and transaction.

## Interface decisions

No interface was removed, renamed or marked obsolete. Repository-wide references support the following decisions. Absence of an in-tree consumer does not establish that a public declaration can be removed or deprecated without reviewing the supported API surface.

| Interface | Decision and evidence |
| --- | --- |
| `IWorkflowTemplateParser` | Retain public declaration. Workflow.Serialization handles declarative input and Workflow.Planning compiles it. No in-tree implementation or registration for this port. |
| `IWorkflowGraphValidator` | Retain public declaration. `WorkflowPlanCompiler` validates the graph. No in-tree implementation or registration for this port. |
| `IGraphPlanner` | Retain public declaration. Runtime consumes `CompiledWorkflowPlan` directly. |
| `IWorkflowReplayVerifier` | Retain public declaration. The integration suite uses Temporal SDK `WorkflowReplayer` directly. |
| `IStepActivityDispatcher` | Retain public declaration. `DynamicWorkflow` schedules through the Temporal SDK. |
| `IAgentRuntimeResolver` | Retain public declaration. `DynamicAgentActivities` resolves `IAgentRuntime` directly. |
| `IRemoteAgentClient` | Retain public declaration. The running agent path uses local MAF. |
| `IContextProvider` | Retain public declaration. MAF context uses `IAgentContextReader` and its framework context provider. |
| `IAgentEvaluator` | Retain public declaration. Existing MAF guardrails own candidate acceptance. |
| `IBusinessRuleEvaluator` | Retain public declaration. `DeterministicTaskExecutor` uses `DeterministicTaskEvaluator`. |
| `IApprovalCoordinator` | Retain public declaration. `ApprovalCommandStore`, `ApprovalNodeExecutor` and `ApprovalWait` own the existing flow. |
| `IDeploymentManifestReader` | Retain public declaration. `PublishedCatalog` serves verified snapshots through its separate contracts. |
| `IActionReceiptStore` | Retain public declaration. `ToolCallStore` and `IModelCallStore` own separate receipt protocols. |
| `IExecutionJournalWriter` | Retain public declaration. `DynamicStepJournal` and specialized control writers own the actual transactions. |
| `IRunBudget` | Retain public declaration. `PostgresModelCallStore` and `HierarchicalBudget` implement the running accounting path. |
| `IWorkerHealthReader` | Retain public declaration. Health and readiness use `WorkerOperationsProbe` and `ExecutionTelemetry`. |
| `IWorkflowEngine` | Retain and extend. Dispatcher consumes it, Temporal implements it, and the typed method preserves the former concrete signature. `SignalAsync` remains for public compatibility. |
| `IWorkflowAdmissionReader` | Retain. Dispatcher and Temporal now both consume the scoped port. |
| `IPublishedExecutionReader` | Retain the public deployment-scoped API and registration. Its deployment read is separate from activity lease checks. |
| `IBoundPublishedExecutionReader` | Add the scoped internal port used by both nontransactional activity readers. Catalog calls made inside an existing transaction stay with Infrastructure. |
| `IRunActivityAuthorizer` | Retain. `ActivityScope` binds and releases the lease. The bound reader reuses the existing DB authority check. |
| `IRunTraceContext` | Retain. `ActivityScope` uses it after bind. Context changes belong to Phase 3. |
| `IRunJsonArtifacts` | Retain. Current consumers include MAF, task and tool paths and provider adapters. |
| `IExecutionPolicy` | Retain. The model key is used by MAF. Phase 1 does not alter the existing keyed registrations or tool authority. |
| `ITaskRuntime` | Retain. Task activity passes it through to `DynamicNodeExecutor` in Infrastructure. |
| `ITaskExecutor` | Retain. `TaskExecutorRegistry` resolves the concrete implementation for the pinned kind. |
| `IToolInvoker` | Retain. Governed tasks and MAF functions call its separate entry points. |
| `IToolAdapter` | Retain. This existing internal port is resolved by handler key in `ToolInvoker`, with three concrete adapters and scoped registrations. |
| `IRegisteredBusinessActivity` | Retain. The public SDK bridge is keyed by `HandlerKey` and consumed by `BusinessActivityExecutor`. |
| `IBusinessActivity<TInput,TOutput>` | Retain. It is the public typed SDK input/output contract used by business modules. |
| `IBusinessModule` | Retain. Task Worker composes the optional Order Management module through the SDK contract. |
| `IAgentRuntime` | Retain. Agent activity resolves this port. |
| `IMafAgentInvoker` | Retain. `MafAgentRuntime` calls this port. Runtime simplification belongs to Phase 4. |
| `IPinnedAgentExecutionReader` | Retain. The MAF invoker and model gateway read its verified pins. Its implementation now uses the scoped bound reader. |
| `IAgentContextReader` | Retain. MAF and ModelGateway use its context checks and reads. |
| `IModelGateway` | Retain. `GatewayChatClient` routes inference through it. |
| `IModelCostPlanner` | Retain. ModelGateway reads exact pinned quotes through it. |
| `IExecutionCapacityLimiter` | Retain. ModelGateway leases local model call capacity through it. |
| `IModelCallStore` | Retain. ModelGateway uses exact model receipt, claim and settlement operations. |
| `IModelProviderClient` | Retain. The Agent host wires `ProviderRouter` through it. |
| `IModelProviderPreflight` | Retain. The current router implements it and ModelGateway calls it. Provider protocol changes belong to Phase 5. |

## Compatibility and rollback

Changes are in `Runtime.Abstractions/Contracts/IWorkflowEngine.cs`, the dispatch host and composition, scoped publication reader registration and the plan/pinned-agent consumers under `src/ExecutionPlane`. The integration test project references the dispatcher assembly so it can exercise the real delivery loop with a fake engine. No new packages or package lock edits are required. The Execution Plane onboarding reflects the runtime paths.

Rollback uses the earlier matched runtime assemblies and dispatcher binary. There are no schema, queue, identity, activity registration, or persisted payload migrations for this phase. The existing deployment drain instructions still apply. The scoped mock fixture and current-history replay do not establish compatibility with historical deployments or real providers.

## Verification

- Locked solution restore and final Release solution build passed. NuGet reported `NU1903` for the existing `YamlDotNet` 16.3.0 reference in Workflow.Serialization and the integration project. The build recorded zero errors.
- The full Execution Plane runner passed 50 runtime unit tests and 78 integration tests, with zero skips. The final build passed a focused rerun of all 29 notification, authority, fan-out replay, engine mapping, bound-reader and advanced agent cases. Both runs used disposable PostgreSQL and Temporal, real worker processes, mock inference and synthetic connectors. Both fixtures were removed after the runs.
- `DurableDispatchEngineTests` used a fake engine and the real outbox. It verified start ACK before first bind, start bind before matching ACK, and a conflicting ACK that kept the command pending and preserved the mapped execution. `BoundPublishedExecutionReaderTests` warmed the cache, denied a different admitted start, then denied both a replaced attempt and a revoked deployment grant.
- `TemporalNotificationTests` replayed pending and completed approval Signal and Update histories. `ParallelRecoveryTests` replayed pending fan-out histories with and without a settled task receipt, then completed after worker replacement. No historical deployment fixture was available in the checkout.
- Scoped `dotnet format --verify-no-changes`, the XML summary check and `git diff --check` passed on the Phase 1 edits. The formatter reported a workspace-load warning without formatting diagnostics.
