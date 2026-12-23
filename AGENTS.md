# WionAgent Platform v2.0 — implementation rules
- Preserve deterministic Temporal code; every DB/provider/tool call is activity or dispatcher I/O.
- Never bypass IModelGateway or IToolInvoker. No hidden model retries, unbounded function invocation or mutation inside Agent.Worker.
- Scope trusted identity before input; all writes require exact runtime lease or operator scope. Recheck live ACL before I/O and release.
- Separate stable business identities, model slots and activity attempts/fences. Never resend a committed claim.
- Immutable manifest/dependency/document versions. Publish a new version for semantics or prices. Do not cache revocation.
- No DB transaction spans external RPC. Reserve/claim/ledger and settle/ledger atomic.
- Candidate output never accepted without receipt and guardrails. No raw prompt, memory, secret or artifact logging.
- Context and history hooks read only; conversation writes exclusively in accepted terminal transaction with consent/CAS.
- Keep YAML and SDK declarative; no user-supplied code, raw endpoints or model-derived subject authority.
- Maintain mock demo, locked restore and runnable tests. Stop older hosts and drain previous histories before upgrade.
- New operational failure tests assert durable outcomes. Keep Identity-only protocol and console tests in `src/IdentityPlane/tests` and Control-only HTTP and browser checks in the Control Plane. Keep platform migration and scoped PostgreSQL tests in `src/Persistence/tests`; keep runtime units and worker/dispatcher integration in `src/ExecutionPlane/tests`. Keep compiler tests in `src/Workflow/tests` and cross-plane scenarios in root `tests/`. The root E2E runner uses the default Compose stack and real OIDC for business commands.
- Review docs/WIONAGENT.md before expanding.

- Control Plane is Vertical Slice. Keep DTOs/handlers in feature folders, EF no-tracking bounded reads, raw SQL transactional commands. No generic CRUD abstractions.
- No management CLI in any worker; HTTP API owns authoring/operations; bootstrap is deployment-only.
- Scope from explicit route + verified subject + live database membership, not body/headers. Scope binding is immutable per DI scope. No owner credential in API.
- Preserve immutable published versions and audit. Optimistic draft revision plus explicit pinned agent drafts and atomic publish.

- Shared worker fleet discovers assigned projects through the agent or task pool. Do not introduce per-project host or Npgsql pools.
- Task Worker binds the exact workflow/control and task execution queues and leases under the task credential. Reserve distinct workload slots under the same pool. During split-host rollback, each host binds only its own queue.
- Use one task activity and resolve the executor by the immutable TaskKind. Bind exact task, operation and connection versions on publication. Recheck live grants before dispatch and result release under the project-policy lock.
- Use approved HTTP origins and typed bindings. Persist send-once receipts through IToolInvoker. Keep pure tasks deterministic and bounded. Agent functions remain activity-local and read-only.
- Project policy locks precede run locks, budget transactions keep org then project order. Never rewrite immutable model prices or reset pending holds.


- Custom grants may only express read/edit/publish/operate. Never allow an automation credential to administer people, orgs or secrets. Validate live account expiry, exact project, revision and permission; no plaintext token storage.
- Credential vault uses a key separate from artifact encryption. A revoked or undecryptable explicit credential must never fall back to a shared key. Never log secrets, authorization headers or provider bodies.
- Price versions are immutable and content addressed. Registry enable state and credential availability are live; a committed claim remains a send-once boundary. Never silently change a pinned price.
- Monthly caps must be checked in the same transaction as ledger reserve, not with an eventually consistent dashboard. Reconcile to the original claim month in UTC; retain known and pending usage across rollovers.
- Worker topology is operator-owned. Drain before changing shard configuration or execution queues. Fixed metric labels; no tenant/run IDs, content or tokens as metric labels.
- Test against fresh PostgreSQL and Temporal, retain operational regression coverage for current contracts, and distinguish mock verification from real-provider/production validation.
- Platform catalog is global immutable metadata; only verified platform admin can register or change global enable state. Org/project entitlements are independent CAS grants. All three must permit exact model version including built-ins; provider flag is additional restriction, not a grant.
- Live model checks use shared advisory transaction lock keyed by model version; governance writes use exclusive lock; project-policy lock precedes model lock. Never hold across RPC. Missing/revoked grant denies fresh publish/admission/claim. Replay existing receipt never resends or re-prices.
- Database.Migrations owns the platform schema. Run its deployment job before bootstrap and hosts. Adopt only the verified 001–008 legacy contract after a coordinated drain. Keep historical SQL in Git history. Use dag-v5 with the shared queue and task credential contract. Preserve immutable versions and keep Identity migrations separate.

## C# readability

- Give each class one cohesive responsibility. A handler should make its use case readable top to bottom. Keep framework glue, domain rules, and persistence details in the components that own them. Extract a helper or class when it has a clear responsibility and name.
- Use four spaces, braces on separate lines, and one statement per line. Use braces for control flow, including a guard with a single return. Use blank lines between logical steps. When a signature or call wraps, put one parameter or argument per line. Put the stages of a multi-step LINQ query on separate lines.
- Prefer descriptive names, guard clauses, and a direct success path. Name a complex predicate when that clarifies the decision. Keep cancellation, transaction order, and error handling visible at their boundaries. Use structured logging for operational events and apply the repository's content restrictions.
- Aim for at most 200 nonblank, non-comment lines per handwritten class and 50 per method. Review anything over either threshold and split along responsibility boundaries when that improves the code. Explain exceptions in the PR when cohesion or an atomic/replay-sensitive boundary is clearer as one unit. Apply the thresholds across partial declarations and exclude generated code from this review.
- Apply the formatter to new or changed C# files in the current PR. Review class size, responsibility, and query/call layout alongside the formatting check. Preserve existing behavior, transaction boundaries, and Temporal replay when restructuring code.

---

## Mandatory C# coding and formatting convention

Apply these rules to all WionAgent C# work alongside the readability rules above and the applicable scoped instructions. Use braces for guard returns under the current repository rules. The canonical example illustrates layout, and its braceless guards illustrate the conditional exception for a local repository style that permits them.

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

The canonical class illustrates formatting. For execution lifecycle requirements, see [the Execution Plane refactoring specification](docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR.md#7-step-execution-lifecycle).

### C# enforcement checklist

- [ ] Read and reconcile the applicable scoped AGENTS instructions before editing.
- [ ] New/changed public XML summary tags are on their own lines.
- [ ] Multi-parameter constructors and method signatures match canonical layout.
- [ ] No unrelated whole-file or repository-wide formatting changes.
- [ ] Run existing formatting/analyzer command where supported (e.g. `dotnet format WionAgent.sln --verify-no-changes` if compatible with the pinned SDK and repository policy; avoid auto-reformatting unrelated files).
- [ ] Review diff; report any pre-existing style failures separately.

Suggested CI/manual guard: inspect added C# lines or the changed members for `^\s*///\s*<summary>\s*\S` or `^\s*///\s*\S.*</summary>\s*$`. Use a Roslyn-based analyzer if robust syntax-aware enforcement is needed; a regex is only a lightweight check and must not flag valid tag-only closing lines. Do not apply it indiscriminately to this Markdown document or legacy files. Existing `.editorconfig` remains the formatting baseline, with supplemental project instructions for conventions not expressible there.

---
