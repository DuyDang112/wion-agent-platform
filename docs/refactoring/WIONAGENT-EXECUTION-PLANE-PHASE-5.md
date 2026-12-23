# Phase 5 — Model and tool boundaries

Status **Verified locally**

## Ownership and contracts

`Runtime.Models` owns `ModelGateway`, its canonical prompt and wire payload
validation, post-claim dispatch and accounting coordination, and the local
capacity limiter. The quote planner still reads the exact deployment, model,
and price pins through `PublishedCatalog` in Infrastructure. The Agent Worker
registers the model gateway and provider in the activity scope. The capacity
limiter is shared across scopes in the process. MAF uses the same canonical
model payload code as the gateway and continues to invoke it through
`IModelGateway`. [Model gateway](../../src/ExecutionPlane/Runtime.Models/Gateway/ModelGateway.cs) ·
[Model dispatch](../../src/ExecutionPlane/Runtime.Models/Gateway/ModelDispatch.cs) ·
[Price lookup](../../src/ExecutionPlane/Runtime.Models/Pricing/PinnedModelCostPlanner.cs)

The old provider client and optional preflight interfaces are now one
`IModelProvider` protocol. `PrepareAsync` checks availability before claim.
`CheckBeforeSendAsync` rereads the live route availability and organization
credential after claim and binds the exact returned permit. `SendAsync` uses
that bound request and permit once. The Agent Worker keeps the concrete router
because it resolves current model access and organization credentials from
PostgreSQL. The existing adapter result retains usage certainty, and the
gateway treats each failure after entering send as ambiguous.
[Provider contract](../../src/ExecutionPlane/Runtime.Models/Providers/IModelProvider.cs) ·
[Provider router](../../src/ExecutionPlane/Workers/Execution.Agent.Worker/Providers/ProviderRouter.cs)

`Runtime.Tools` owns `ToolInvoker` and its adapter-facing dispatch contract.
The gateway uses internal claim, confirm, and unknown-outcome operations and
an activity-scoped authority interface. Infrastructure implements both
interfaces and owns connector configuration and transport. The model and tool
stores retain their own receipt types and transactions. The tool entry points,
quote planner and capacity interface names, and keyed SDK registration are
retained. [Tool gateway](../../src/ExecutionPlane/Runtime.Tools/Gateway/ToolInvoker.cs) ·
[Connector registration](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/Connectors/ConnectorRegistration.cs) ·
[Tool store](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/ToolCallStore.cs)

## Durable behavior and compatibility

- INV-02, INV-03, INV-06–08, and INV-19. The gateways authorize bound scope,
  compare exact pins and artifacts, and use the original slot and action
  identities, fingerprints, and canonical wire bytes to replay receipts. Scoped
  providers and tool adapters keep live credentials and authority in the
  current activity.
- INV-09–12 and INV-14. Model claim still reserves against the pinned quote and
  writes the ledger before dispatch. Known usage settles using the same permit,
  a definitive pre-send abort releases the hold, and ambiguous sends retain it.
  Tool claims still validate exact mutation approval and input. Live checks run
  before connector I/O, and confirmation verifies authority and atomically saves
  the receipt and artifact. Both stores keep their original lock ordering.
- INV-13, INV-17, and INV-20. Candidate guardrails, step release, and terminal
  acceptance continue at their existing boundaries. Existing `dag-v5` payloads,
  queues, registered Temporal types, and persisted receipt formats apply to both
  rollout and rollback. Use the existing drain procedure when switching worker
  binaries.

The provider interfaces and capacity limiter assembly are CLR composition
changes. Custom hosts that used the former provider types need to rebuild
against `IModelProvider` and call `AddWionAgentModelRuntime` when configuring
model execution. The public gateway and SDK method contracts are the same.

## Verification

| Check | Command and result |
| --- | --- |
| Locked restore and solution build | `dotnet restore WionAgent.sln --locked-mode -p:NuGetAudit=false` and `dotnet build WionAgent.sln --no-restore` passed. The build with NuGet audit enabled flagged the existing `YamlDotNet` 16.3.0 advisory (NU1903). |
| Runtime unit tests | `dotnet test src/ExecutionPlane/tests/WionAgent.Runtime.UnitTests --no-build --no-restore`. 60 passed, including project dependency boundaries and scoped DI registrations. |
| Execution Plane integration | `bash src/ExecutionPlane/tests/run.sh --filter …`. 46 passed on disposable PostgreSQL and Temporal. Includes authority and receipts, provider rotation and revocation, HTTP and MCP tools, approved mutation recovery, advanced agents, budget and fault scenarios, and Temporal history replay. |
| Cross-plane regressions | `bash tests/run-cross-plane-regressions.sh --filter …`. Six passed covering monthly budgets and ledger reconciliation, per-agent model pins, run APIs, and model and tool receipt reconciliation. |
| C# formatting | The scoped `dotnet format whitespace --verify-no-changes` check passed for the new modules, updated MAF members, router, and new test files. Checking full legacy files also surfaced existing whitespace diagnostics in unchanged members. |

Provider rotation uses the real OpenAI HTTP adapter with a synthetic transport.
The test observes the committed fence before changing the credential, then
reads back the durable receipt and reservation after replay. Production
provider calls and performance benchmarking are outside this verification.
