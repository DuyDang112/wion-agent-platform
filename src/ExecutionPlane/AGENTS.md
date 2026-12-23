# AGENTS.md

<!-- BEGIN WIONAGENT EXECUTION PLANE RULES -->

## Overview

WionAgent Execution Plane runs published workflows. Temporal owns durable orchestration.
PostgreSQL owns business progress, receipts, approvals, accepted output and cost accounting.
Apply these instructions to Execution Plane code and its related tests.

- Read applicable repository instructions, the current onboarding and the closest working slice.
- For this refactor, use `docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md`.
  Verify paths, actual registrations, SQL and tests before editing. Work on the requested phase.
- Preserve existing guidance outside this block. Merge by marker, without duplicating this block.
- Keep changes reviewable. Do not format unrelated files, deploy or rewrite persisted histories.

## Tech Stack

- C# and .NET, Temporal .NET SDK, PostgreSQL, Npgsql, EF Core and Microsoft Agent Framework.
- Use pinned repository versions, the shared Result API, existing telemetry and shared migrations.
- Use the existing test runner, xUnit, PostgreSQL Testcontainers and an isolated Temporal service
  for the applicable suites. Reuse working PostgreSQL and Temporal fixtures.

## Architecture

- Preserve the three default processes. Durable Dispatch handles the outbox and projection.
  Task Worker polls workflow/control and task queues with separate concurrency limits.
  Agent Worker hosts agent activities. Keep the separate Workflow Worker rollback option.
- Use feature folders inside the current runtime projects. Keep pure decisions close to their
  business owner. Keep SQL, locks, credentials and provider I/O at the existing boundaries.
- Do not copy the Control Plane module hierarchy or HTTP handler conventions into the runtime.
- Keep immutable snapshots separate from live checks. Never cache authority in a plan snapshot.
- Preserve the exact plan, workflow, activity, queue, signal, update and serialized payload contracts.
  The documented baseline is `dag-v5` and `wionagent.dynamic-workflow.v4`. Verify the checkout.
- Keep workflows deterministic. Use SDK workflow APIs for time, waiting and scheduling.
  Keep database, provider, HTTP, filesystem and ordinary clock calls outside workflow code.
- Keep Execution Plane independently executable with published fixtures and no Control API host.

## Project Structure

Paths are relative to `src/ExecutionPlane/`. Prefer existing folders and assembly names.

- `Runtime.Abstractions/` holds stable identities, scope, payloads and actual cross-boundary ports.
- `Runtime.Core/` coordinates step execution and pure decisions. Do not depend on infrastructure.
- `Runtime.Temporal/` owns workflows, activities, binding integration, dispatch adapter and polling.
- `Runtime.Infrastructure/` owns PostgreSQL transactions, authorization, publication and journals.
- `Runtime.Tasks/` resolves pinned TaskKind and executes pure, business and connector tasks.
- `Runtime.MAF/` owns context, agent sessions, function mediation and guardrails.
- `Runtime.Models/` owns the model gateway and provider dispatch protocol.
- `Runtime.Tools/` owns tool invocation and connector adapters.
- `Workers/` composes hosts and configures lifetimes. Keep activities thin.
- `tests/` contains independent runtime suites and the execution runner.
- Shared Data and Migrations stay outside both planes. Keep one platform migration history.

## File Naming

- Prefer one cohesive type per file. Match the file name to the main type.
- Use domain verbs and nouns such as `StepReleasePolicy`, `StepOutputVerifier` and `ParallelJoin`.
- Use `I<Name>` for a real port. Use `<Feature>Tests.cs` for related scenarios.
- Keep partial files for one cohesive owner only. A partial class does not create isolation.
- Preserve wire identifiers independently of C# type names. Check DI, reflection, SDK registrations,
  serialization, metrics, external consumers and history before removing or renaming a type.

## Code Conventions

- File-scoped namespaces, UTF-8, LF, four spaces, no tabs or trailing whitespace, final newline.
- Prefer internal sealed classes, primary constructors for simple DI and immutable records for
  messages where compatible with the current serializer. Preserve public contract accessibility.
- Use Allman braces for every control block, including a single guard return.
- In declarations with two or more parameters, start the list on the next line and put one
  parameter per line. Apply to constructors, records, methods, interfaces and delegates.
- Keep short calls together. Break long awaited chains at the member access. Use `Async` for
  asynchronous methods. Respect existing SDK signatures and pass the cancellation token last.
- Keep a result assignment adjacent to its guard. Insert one blank line between logical stages,
  after a guard before the next step, between members and between types. Keep `else`, `catch`
  and `finally` adjacent to their closing brace. No empty line just inside braces.
- Target 100 columns of C# with a 120-column limit for ordinary code. Preserve protocol literals
  and multiline SQL. Document narrow exceptions instead of rewriting durable values.
- Write short English comments for invariants and failure semantics. Limit every comment line to
  100 columns including indentation. Put XML opening, body and closing tags on separate lines.

```csharp
/// <summary>
/// Reuses a committed receipt only after the current attempt has been authorized.
/// </summary>
```

### When to split a class

- Separate pure decisions from I/O if they have independently testable inputs and outcomes.
- Keep lock acquisition, checks and writes under one transaction owner. Helpers must not commit.
- Keep single-use transformations private and static. Inline pure forwarding wrappers after
  verifying they add no lifetime, authorization, retry, telemetry or compatibility behavior.
- Review methods over 60 logical lines, classes over 200 lines or constructors with more than
  five dependencies. These are review signals. Split by responsibility and reason to change.
- Avoid new interfaces for local helpers. Preserve ports for inversion, plugins, SDKs and I/O.

## Patterns We Use

- Use the repository Result pattern for expected failures. Preserve existing error codes,
  Temporal retry classifications and SDK cancellation behavior. Propagate unexpected faults.
- Bind each activity from real Temporal metadata into a fresh DI scope before reading input.
  Validate assignment, identity, credential, queue, attempt, lease and fence. Heartbeat and
  release only the exact lease owned by this attempt. Stale cleanup must be harmless.
- Reuse `StepExecutionPipeline` for task, agent and switch. Prepare can replay a verified receipt.
  Execute outside the prepare transaction. Completion revalidates authority and verifies output.
  Keep join, map, approval and finalization on their specialized transaction paths.
- Use EF Core directly for suitable reads and straightforward writes. Use no-tracking projections
  for read models. Preserve reviewed parameterized SQL for atomic claims, ordered locks, fences,
  compare-and-swap updates and accounting where required. Keep SQL in its persistence owner.
- Keep scope binding, all protected reads and conditional writes on the same connection and
  transaction. Preserve project-policy-before-run locking when required and existing ledger order.
- Atomically persist admission, encrypted input, start command and initial activation if required.
  Claim and commit before RPC. ACK only with the matching fence and exact Temporal Run ID.
- Distinguish workflow history replay, step receipt replay and external receipt recovery.
  A new activity attempt does not grant a second provider send for the same action.
- Require durable permits and live preflight. A timeout after possible dispatch is ambiguous.
  Never resend a Dispatching or Unknown call. Preserve uncertainty if marking unknown fails.
- Keep model and tool protocols distinct. Settle known model usage exactly once per slot with
  pinned price and claim month. Retain uncertain holds. Agent functions remain pinned read-only.
  Mutation requires the exact approved edge and input. Confirm tool receipt and artifact together.
- Keep fork membership and schedule order pinned. Join verifies the full receipt set. Propagate
  cancellation separately from ordinary member failure. Preserve reconciliation precedence.
- Treat approval notifications as wake-ups. Resolve the committed gate using the database clock.
  Finalize accepted output, end receipt and eligible consent-bound memory CAS atomically.
  Temporal completion alone cannot synthesize an accepted business output.
- Log only permitted IDs, outcome codes and bounded metadata. Exclude prompts, memory, payloads,
  credentials and sensitive values. Keep high-cardinality identifiers out of metric labels.

## Patterns We Do NOT Use

- Generic repositories, extra Unit of Work wrappers, MediatR, AutoMapper or duplicate Result types.
- Generic retry around external sends, hidden SDK retries or network calls inside SQL transactions.
- A universal gateway for model and tool permits, or a universal journal for every node type.
- Runtime dependency on Control Plane modules, API startup or automatic schema migration.
- Unverified changes to grant checks, deadlines, IDs, queue names or Temporal command order.

## Testing

- Name tests `[Method]_[Scenario]_[ExpectedResult]`. Extend existing scenario suites first.
- Run domain and policy tests, architecture checks, Roslyn style checks and affected integration
  suites. Test storage on real PostgreSQL with non-owner roles and production migrations.
- Use two connections and bounded barriers for races. Read final state through a fresh connection.
  Test unknown outcomes, stale fences, rollback, duplicate delivery and cross-project isolation.
- Count physical provider calls at the fake HTTP server. Check receipt, artifact and ledger state.
  Use real Temporal integration for cancellation, timers, signals, updates, recovery and cutover.
  Replay representative older histories with candidate registrations before compatibility changes.
- Limit database resets to disposable fixtures. Use Respawn only for safe tables. Leave migration
  history and immutable records protected. Never substitute an in-memory provider for SQL tests.
- For runtime changes run the relevant commands below from repository root. Confirm the current
  runner forwards filters and that matching tests ran. Use the full suite for release evidence.

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore
CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh
dotnet format WionAgent.sln --verify-no-changes --no-restore --include src/ExecutionPlane
```

## DI Registration

- Keep provider, adapter and executor registration at the current composition roots.
  Validate missing and duplicate keys. Do not fall back to an unpinned executor.
- Reuse shared infrastructure registrations only with identical role, lifetime and configuration.
  Never share scoped state across activities. Test both default and rollback compositions.
- Report changed paths, preserved contracts, exact commands, pass/fail/skip counts, blockers,
  before/after evidence and rollback. Do not claim production readiness from a green build alone.

<!-- END WIONAGENT EXECUTION PLANE RULES -->
