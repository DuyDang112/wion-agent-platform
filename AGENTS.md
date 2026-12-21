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
- New operational failure tests assert durable outcomes. Keep tests in Workflow.UnitTests and Execution.E2E.Tests.
- Review docs/WIONAGENT.md before expanding.

- Control Plane is Vertical Slice. Keep DTOs/handlers in feature folders, EF no-tracking bounded reads, raw SQL transactional commands. No generic CRUD abstractions.
- No management CLI in any worker; HTTP API owns authoring/operations; bootstrap is deployment-only.
- Scope from explicit route + verified subject + live database membership, not body/headers. Scope binding is immutable per DI scope. No owner credential in API.
- Preserve immutable published versions and audit. Optimistic draft revision plus explicit pinned agent drafts and atomic publish.

- Shared worker fleet discovers assigned projects; preserve exact queue/workflow identities. Do not introduce per-project host or Npgsql pools.
- Execution.Task.Worker binds each attempt to the verified workflow, activity or tool pool before resolving that pool's credential. Keep separate slot budgets and readiness per logical pool.
- Route task aliases through existing activity identities. Bind exact task, operation and connection versions on publication. Recheck live grants before dispatch and result release under the project-policy lock.
- Use approved HTTP origins and typed bindings. Persist send-once receipts through IToolInvoker. Keep pure tasks deterministic and bounded. Agent functions remain activity-local and read-only.
- Project policy locks precede run locks, budget transactions keep org then project order. Never rewrite immutable model prices or reset pending holds.


- Custom grants may only express read/edit/publish/operate. Never allow an automation credential to administer people, orgs or secrets. Validate live account expiry, exact project, revision and permission; no plaintext token storage.
- Credential vault uses a key separate from artifact encryption. A revoked or undecryptable explicit credential must never fall back to a shared key. Never log secrets, authorization headers or provider bodies.
- Price versions are immutable and content addressed. Registry enable state and credential availability are live; a committed claim remains a send-once boundary. Never silently change a pinned price.
- Monthly caps must be checked in the same transaction as ledger reserve, not with an eventually consistent dashboard. Reconcile to the original claim month in UTC; retain known and pending usage across rollovers.
- Worker topology is operator-owned; shard changes require a coordinated drain. No queue identity changes. Fixed metric labels; no tenant/run IDs, content or tokens as metric labels.
- Test against fresh PostgreSQL and Temporal, preserve full prior regression suite, exercise upgrade with v1.9 data, distinguish mock verification from real-provider/production validation.
- Platform catalog is global immutable metadata; only verified platform admin can register or change global enable state. Org/project entitlements are independent CAS grants. All three must permit exact model version including built-ins; provider flag is additional restriction, not a grant.
- Live model checks use shared advisory transaction lock keyed by model version; governance writes use exclusive lock; project-policy lock precedes model lock. Never hold across RPC. Missing/revoked grant denies fresh publish/admission/claim. Replay existing receipt never resends or re-prices.
- Database.Migrations owns the platform schema. Run its deployment job before bootstrap and hosts. Adopt only the verified 001–008 legacy contract after a coordinated drain. Keep historical SQL in Git history. Use the current dag-v4 queue and task credential contract for platform deployments. Preserve immutable versions and keep Identity migrations separate.
