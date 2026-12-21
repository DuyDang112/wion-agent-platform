# WionAgent Platform — v2.0 system documentation

> Current candidate topology, task authoring, configuration and migration are
> in [V2.3](V2.3.md). Authenticated MCP and OpenIddict are in [V2.2](V2.2.md).

> **v2.1 preview overlay:** Read [V2.1](V2.1.md) first for organization provider credentials, per-agent models, MCP registry, IdentityPlane, migration 005 and new validation status. The remaining sections document the v2.0 foundation; historical validation only applies to v2.0. Conflicts are superseded by the v2.1 overlay.

This is the foundation system manual for developers, platform and
tenant administrators, SREs and security reviewers. It describes implemented
behavior, explicit constraints, local verification and prerequisites for a
production rollout. It is not a certification or a throughput guarantee.

- [1. Scope and system principles](#1-scope-and-system-principles)
- [2. Architecture and data model](#2-architecture-and-data-model)
- [3. Quick start and integration](#3-quick-start-and-integration)
- [4. Tenant identity and permissions](#4-tenant-identity-and-permissions)
- [5. Model catalog and entitlements](#5-model-catalog-and-entitlements)
- [6. Authoring and durable execution](#6-authoring-and-durable-execution)
- [7. Agent runtime and tools](#7-agent-runtime-and-tools)
- [8. FinOps, reliability and security](#8-finops-reliability-and-security)
- [9. API reference](#9-api-reference)
- [10. PostgreSQL deployment and upgrade](#10-postgresql-deployment-and-upgrade)
- [11. Testing and validation](#11-testing-and-validation)
- [12. Operations and production readiness](#12-operations-and-production-readiness)
- [13. Engineering decisions and roadmap](#13-engineering-decisions-and-roadmap)

The v2.3 fleet uses [Execution.Task.Worker](../src/ExecutionPlane/Workers/Execution.Task.Worker/README.md)
for the workflow, activity and tool pools. The layout below describes the
historical v2.0 deployment from before worker consolidation.

## 1. Scope and system principles

WionAgent is a multi-tenant execution and governance platform for bounded
AI-assisted business workflows. .NET 10, Microsoft Agent Framework (MAF),
Temporal, PostgreSQL, ASP.NET Core Minimal APIs/Swagger, EF Core and Npgsql.
It is not a general-purpose arbitrary-code workflow runner or an identity
provider. One API and five independently scalable shared worker types serve
multiple organizations/projects. Business teams author workflows using YAML,
C# SDK or JSON/drafts through the API; no management CLI and no fixed
RefundAdviceWorkflow. The order/refund examples are synthetic.

**Control Plane** owns directory, authorization, authoring, immutable publication,
platform model catalog, organization/project model entitlements, settings,
budgets and operations. **Execution Plane** owns durable admission, dispatch,
Temporal replay, scoped activity authorization, MAF inference/tool calls,
encrypted artifacts, receipts and the accounting ledger.

Version 2.0 adds global model and price catalog, hierarchical entitlement
and migration; all existing 1.9 functions remain. UI and further Production
Hardening are expressly deferred. The local mock and one exact OpenAI adapter
contract are supported; additional providers/model families require a tested
adapter release. Existing v1.9 production guards/templates remain, but
production HA, live TLS/OIDC canaries, KMS and distributed rate-limit validation
are outstanding. See §12.

### Non-negotiable invariants

| Boundary | Rule |
|---|---|
| Tenancy | Execution identity includes organization + project; neither body nor model text can select authority. Scope every DB checkout and query. |
| Authorization | Verify human/service identity, live memberships, worker assignment and exact activity fence; no admin credential in normal hosts. |
| Versioning | Immutable canonical graph/capability/model/price/deployment snapshots. New content means new version. Never silently reroute. |
| Model access | All three live grants AND provider flag, including built-ins. Cache immutable pins only. |
| Durable execution | Commit admission + outbox together. Temporal workflow history is deterministic; all I/O is an activity or independent dispatcher. |
| Idempotency | Stable run/step/call identities; conflict on changed fingerprint. New attempts have distinct fences; no resend after committed model/tool claim. |
| FinOps | Reserve atomically before external send; settle known usage or keep unknown hold. Preserve original pinned price and UTC claim month. |
| Safety | Exact schema, scoped artifact, bounded context, metered gateway, approved mutation edge and validated candidate before acceptance. |
| Data | Encrypt run JSON/credential secrets, separate keys. No prompts, raw provider bodies, secrets or memory in logs or Temporal history. |

## 2. Architecture and data model

### System context and deployment

```mermaid
flowchart TB
    H[Human or future UI / Swagger] --> CP[ControlPlane.Api]
    S[Project service account] --> CP
    IDP[OIDC identity provider] --> CP
    CP --> IAM[Live identity and membership]
    IAM --> DB[(PostgreSQL)]
    CP --> C[Authoring compiler / publication]
    C --> DB
    CP --> A[Admission / durable outbox]
    A --> DB
    DB --> D[DurableDispatch.Worker replicas]
    D --> T[Temporal namespace]
    T --> W[Workflow.Worker replicas]
    T --> X[Activity.Worker replicas]
    T --> G[Agent.Worker replicas / MAF]
    T --> U[Tool.Worker replicas]
    W --> DB
    X --> DB
    G --> M[ModelGateway / model claim]
    M --> DB
    M --> L[Mock or pinned OpenAI]
    U --> DB
    U --> F[Scoped IToolInvoker]
    G --> F
    F --> K[Trusted HTTP / MCP connectors]
    D --> DB
```

Only trusted internal services access PostgreSQL/Temporal. User and machine
clients use HTTP API. Bootstrap is a one-shot trusted deployment provisioner,
not a tenant host or tenant admin CLI. Worker replicas in the same assigned
pool/shard poll the same queues, using a shared database pool and Temporal
client per process with a bounded poller set; workers discover projects without
a per-project process. No external RPC in a SQL transaction.

### Source tree and dependency direction

```text
src/
  BuildingBlocks/           Common result/domain primitives
  Workflow/                Definitions, Compiler, Serialization
  ControlPlane/
    ControlPlane.Api/      Vertical slices: Organizations, Memberships,
                           ProjectSettings, ModelCatalog, Governance,
                           Authoring, Drafts, Deployments, Runs, FinOps…
    ControlPlane.Bootstrap/
  ExecutionPlane/
    Runtime.Abstractions/  Stable execution contracts, identity
    Runtime.Infrastructure/ PostgreSQL + security + publication + accounting
    Runtime.MAF/          Agent runtime, native middleware, GatewayChatClient
    Runtime.Temporal/     Generic deterministic interpreter + activity bindings
    Workers/
      Workflow.Worker/
      Activity.Worker/
      Agent.Worker/
      Tool.Worker/
      DurableDispatch.Worker/
src/SDK/                  Trusted Business.Sdk
modules/                  Business.OrderManagement demo module
definitions/              YAML equivalents, agents and workflows
examples/                 Local HTTP/MCP connector and HTTP-only demo clients
deploy/                   PostgreSQL, K8s and monitoring templates
tests/                    Compiler/runtime unit, real-infra E2E and smoke
```

```mermaid
flowchart LR
    API[ControlPlane.Api] --> INF[Runtime.Infrastructure]
    API --> COMP[Workflow.Compiler]
    API --> SER[Workflow.Serialization]
    API --> SDK[Business.Sdk / module]
    BOOT[ControlPlane.Bootstrap] --> INF
    W[Worker composition roots] --> INF
    W --> TEMP[Runtime.Temporal]
    W --> MAF[Runtime.MAF / Agent host only]
    W --> SDK
    TEMP --> ABS[Runtime.Abstractions]
    MAF --> ABS
    INF --> ABS
    INF --> COMP
    COMP --> DEF[Workflow.Definitions]
    SER --> DEF
    SDK --> DEF
    SDK --> ABS
    ABS --> DEF
    ABS --> BB[BuildingBlocks]
```

The feature slice owns endpoint, DTO and query/command services; shared
persistence/authentication remains infrastructure. Bounded EF no-tracking
queries and parameterized Npgsql commands; no arbitrary generic CRUD.
Infrastructure does not reference ControlPlane.Api or worker hosts.

### Package responsibilities

| Package | Responsibility |
|---|---|
| Workflow.Definitions / Workflow.Compiler / Workflow.Serialization | Contract, deterministic plan and strict YAML |
| Business.Sdk / Business.OrderManagement | Typed declarations and trusted read-only handlers, example integration |
| Runtime.Abstractions | Scope, result/receipt, execution and provider contracts |
| Runtime.Infrastructure | Scoped persistence, catalog/entitlement, authorization, artifacts, FinOps, durable outbox and connectors |
| Runtime.MAF | Native context/chat/agent middleware; metered GatewayChatClient; no concrete PostgreSQL/Temporal dependency |
| Runtime.Temporal | Deterministic generic workflow, activities and shared polling |
| Workflow.Worker | Workflow tasks and control activities |
| Activity.Worker | Trusted typed activity handlers |
| Agent.Worker | MAF and metered provider client composition |
| Tool.Worker | Registered tool connector composition and mutation gate |
| DurableDispatch.Worker | Independent PostgreSQL outbox/Temporal delivery and terminal projection |
| ControlPlane.Api | Vertical slice HTTP management and run operations; no direct provider send |
| ControlPlane.Bootstrap | One-shot trusted operator provisioning |
| OrderConnector.Api | Synthetic local HTTP/MCP example |

### Logical ERD — directory, model catalog and immutable snapshots

Composite org/project IDs below are intentional. Catalog IDs are global UUIDs;
project IDs can repeat across organizations. The diagram shows principal
logical relationships, omitting ancillary metadata/indexes for clarity.
The exact physical schema is in deploy/postgres.

```mermaid
erDiagram
    ORGANIZATIONS ||--o{ PROJECT_DIRECTORY : owns
    ORGANIZATIONS ||--o{ ORG_MEMBERS : authorizes
    PROJECT_DIRECTORY ||--o{ PROJECT_MEMBERS : authorizes
    PROJECT_DIRECTORY ||--|| PROJECT_SETTINGS : configures
    PROJECT_DIRECTORY ||--o{ PROJECT_ROLES : defines
    PROJECT_ROLES ||--o{ SERVICE_ACCOUNTS : binds
    ORGANIZATIONS ||--o{ ORGANIZATION_MODEL_ACCESS : grants
    PLATFORM_MODEL_CATALOG ||--o{ ORGANIZATION_MODEL_ACCESS : allows
    ORGANIZATION_MODEL_ACCESS ||--o{ PROJECT_MODEL_ACCESS : bounds
    PROJECT_DIRECTORY ||--o{ PROJECT_MODEL_ACCESS : grants
    PLATFORM_MODEL_CATALOG ||--o{ PROJECT_MODEL_ACCESS : references
    PLATFORM_MODEL_CATALOG ||--o{ PLATFORM_MODEL_AUDIT : records
    PROJECT_DIRECTORY ||--o{ PUBLISHED_VERSIONS : stores
    PROJECT_MODEL_ACCESS }o--|{ PUBLISHED_VERSIONS : pins_model_price
    PROJECT_DIRECTORY ||--o{ DEPLOYMENTS : publishes
    DEPLOYMENTS }o--o{ PUBLISHED_VERSIONS : pins
    PROJECT_DIRECTORY ||--o{ PROVIDER_CREDENTIALS : owns
    PLATFORM_MODEL_CATALOG {
        uuid model_version PK
        uuid price_version
        text model_json
        text price_json
        text model_digest
        text price_digest
        bool enabled
        bigint revision
    }
    ORGANIZATION_MODEL_ACCESS {
        uuid org PK,FK
        uuid model_version PK,FK
        bool enabled
        bigint revision
    }
    PROJECT_MODEL_ACCESS {
        uuid org PK,FK
        uuid project PK,FK
        uuid model_version PK,FK
        uuid price_version FK
        bool enabled
        bigint revision
    }
    PROJECT_SETTINGS {
        uuid org PK
        uuid project PK
        bigint revision
        text default_provider
        bool allow_mock
        bool allow_openai
    }
    PUBLISHED_VERSIONS {
        uuid org PK
        uuid project PK
        uuid version_id PK
        text kind
        text digest
        text canonical_json
    }
    DEPLOYMENTS {
        uuid org PK
        uuid project PK
        uuid deployment_id PK
        text digest
        text canonical_json
    }
```

### Logical ERD — execution, artifacts, outbox and cost

```mermaid
erDiagram
    PROJECTS ||--o{ RUNS : scopes
    DEPLOYMENTS ||--o{ RUNS : pins
    RUNS ||--o{ OUTBOX : dispatches
    RUNS ||--o{ STEP_EXECUTIONS : journals
    RUNS ||--o{ ARTIFACTS : encrypts
    RUNS ||--o{ MODEL_CALLS : meters
    RUNS ||--o{ TOOL_CALLS : journals
    RUNS ||--o{ APPROVAL_REQUESTS : gates
    MODEL_CALLS ||--o{ USAGE_LEDGER : records
    BUDGET_ACCOUNTS ||--o{ USAGE_LEDGER : allocated_to
    MONTHLY_BUDGETS ||--o{ USAGE_LEDGER : rolls_up
    RUNS {
        uuid org PK
        uuid project PK
        uuid run_id PK
        uuid deployment_id FK
        text status
        text manifest_digest
        text admission_fingerprint
    }
    MODEL_CALLS {
        uuid org PK
        uuid project PK
        uuid run_id PK
        uuid call_id PK
        uuid price_version
        text state
        text accounting
        numeric reserved_usd
    }
    OUTBOX {
        uuid org PK
        uuid project PK
        uuid run_id PK
        uuid command_id PK
        text kind
        text state
        int sequence_no
    }
    MONTHLY_BUDGETS {
        uuid org PK
        text kind PK
        uuid account PK
        date month PK
        numeric reserved_usd
        numeric spent_usd
    }
```

Run/receipt FK or logical association always includes scope; price pin is
immutable even after a live entitlement is revoked. Budget account order is
run, organization lifetime, project lifetime, organization month, project
month. UTC claim month is fixed at reserve, not recomputed at settlement.

### End-to-end workflow execution

```mermaid
sequenceDiagram
    autonumber
    participant Client
    participant API as ControlPlane.Api
    participant DB as PostgreSQL
    participant D as DurableDispatch.Worker
    participant T as Temporal
    participant A as Agent.Worker / MAF
    participant G as ModelGateway
    participant L as LLM provider
    Client->>API: Validate and publish exact workflow + modelVersionId
    API->>DB: Membership, three grants, policy, immutable plan + manifest
    API-->>Client: deploymentId
    Client->>API: POST runs with stable runId, input, budget
    API->>DB: Authorize; check replay; new admission + input + outbox (atomic)
    API-->>Client: 202 + run status URL
    D->>DB: Claim fenced outbox lease
    D->>T: Start with deterministic WorkflowId
    T-->>D: Started / same workflow identity
    D->>DB: Ack exact lease
    T->>A: Pinned node activity (scope, attempt)
    A->>DB: Authorize fence, retrieve input/context and pin
    A->>G: Canonical metered model slot
    G->>DB: Check receipt; live grants; reserve + claim + ledger
    alt already claimed or settled
        DB-->>G: Existing receipt, never resend
    else fresh committed claim
        DB-->>G: Send permit
        G->>DB: Fresh provider preflight
        G->>L: One bounded provider request outside SQL
        L-->>G: Response / usage or unknown outcome
        G->>DB: Settle usage or retain pending hold
    end
    G-->>A: Exact candidate ref + receipt
    A->>DB: Guardrails, receipt and output acceptance
    A-->>T: Scoped artifact ref
    T->>DB: Via control activity: advance/finalize
    Client->>API: GET run, ledger, accepted output
    API-->>Client: Durable projection and authorized output
```

Workflow worker orchestrates only deterministic graph evaluation; database
interactions in the diagram always mean control activities, not I/O inside the
workflow method. HTTP 202 means admission committed, not successful completion.
An ambiguous provider/tool outcome is not proof of failure or zero charge.

## 3. Quick start and integration

Prerequisites: Docker Engine + Compose v2; .NET 10 SDK for local build and
Python 3 standard library for HTTP demos. Use only disposable local resources.
From repository root:

```bash
docker compose up -d --build
docker compose ps -a
```

Wait for successful bootstrap and all shared workers. Swagger
http://localhost:8090/swagger/index.html; OpenAPI
http://localhost:8090/swagger/v1/swagger.json; Temporal UI
http://localhost:8233. Check /healthz (liveness), /readyz (DB readiness).
Compose uses a local Temporal dev service and PostgreSQL: never production.
Existing v1.9 volumes must follow §10, not rerun init scripts. The main
Compose project name intentionally remains stable to preserve volumes across
upgrades, while v2.0 images have new tags. To run a separate fresh local
environment, first stop any old service using the demo ports, then use
`docker compose -p wionagent-v20-fresh up -d --build`.

### Local authorization and examples

In Swagger click Authorize and paste the raw token, not the Bearer prefix.

| Local identity | Synthetic token |
|---|---|
| platform-admin | local-api-platform-admin-token-change-me-01 |
| reader | local-api-reader-token-change-me-01 |
| editor | local-api-editor-token-change-me-01 |
| publisher | local-api-publisher-token-change-me-01 |
| operator | local-api-operator-token-change-me-01 |

Seed organization ID `10000000-0000-4000-8000-000000000001`, project ID
`10000000-0000-4000-8000-000000000002`. Bootstrap only grants both built-in
versions to a newly provisioned seed organization/project; normal API-created
tenants default to an explicit mock entitlement (if enabled upstream) and
mock-only provider policy. Rerunning bootstrap never reenables revoked grants.
All HTTP demos use API, not DB/admin credentials.

```bash
python3 examples/control-plane/demo.py
python3 examples/control-plane/multi_tenant_demo.py
python3 examples/control-plane/enterprise_governance_demo.py
```

The first exercises the seeded collaboration (three mock calls, USD 0.00552);
the second identical project/run IDs in two orgs; the third global registered
rate card, parent/child grants, service token, monthly budgets and disable/replay
(three calls, USD 0.001104). Repeated demos allocate project assignments; see §12.
For mutation examples enable project allowMutations and worker
WION_ENABLE_MUTATIONS=true in the isolated demo; exact approval still required.

### HTTP quick start

Let O = /v1/organizations/{org}; P = O/projects/{project}. Platform admin
POST /v1/organizations with `{"id":"<uuid>","name":"Commerce","budgetUsd":100}`.
Org admin POST O/projects with `{"id":"<uuid>","name":"Orders","budgetUsd":20}`.
The transaction provisions settings, budgets, scoped pins, permitted mock grant,
worker assignments and audit. No worker restart. Retrieve
GET P/catalog/examples/order-agent-collaboration; submit the returned JSON as-is
to POST P/workflows/validate and POST P/workflows/publish. With operator role,
POST P/runs:

```json
{"runId":"<fresh UUID>","deploymentId":"<published UUID>","budgetUsd":0.05,"input":{"orderId":"ORD-1001"}}
```

Poll GET P/runs/{runId}; after completed, GET P/runs/{runId}/output and
P/finops/runs/{runId}/ledger. Retrying with identical ID/payload returns the
admission receipt; changed input or budget is conflict. Use fresh IDs for a
new execution. All 12 embedded examples and YAML/C# authoring remain available.

## 4. Tenant identity and permissions

### Tenant ownership and authorization

Platform administration is a separate permission, not implicit access to a
tenant. Only explicitly configured platform admin subjects may register
catalog versions or create an organization. Creating an organization gives
that creator its initial org-admin membership. An org admin can administer
its projects; a project admin cannot change parent or sibling entitlements.
A service account has exact project scope and cannot administer any level.

| Action | Platform admin only | Org admin | Project admin | Editor | Publisher | Operator | Reader |
|---|---|---|---|---|---|---|---|
| Register / disable platform model, platform audit | yes | no | no | no | no | no | no |
| Create organization | yes | no | no | no | no | no | no |
| Grant org model, list global candidates, org budget/members | no inherent grant | yes | no | no | no | no | no |
| Create project | no inherent grant | yes | no | no | no | no | no |
| Grant project model, settings, members, provider credential, budget | membership only | yes | yes | no | no | no | no |
| Read project / available models | membership only | yes | yes | yes | yes | yes | yes |
| Author / validate | membership only | yes | yes | yes | no | no | no |
| Publish / revoke deployment | membership only | yes | yes | no | yes | no | no |
| Admit / cancel / approve / read accepted output / reconcile | membership only | yes | yes | no | no | yes | no |

Custom roles independently combine read/edit/publish/operate. Org member alone
does not grant project access. A subject may belong to multiple orgs/projects;
same UUID in a different org is a different tenant. Membership changes lock
the org row and recheck human administrator, with last-admin protection.
OIDC verifies signature, issuer, audience and expiry; stable sub is the
identity, permissions are live DB grants, not token-supplied tenant claims.

Scoped PostgreSQL connections set wion.org/wion.project on every checkout.
Predicates and RLS enforce project scope, organization entitlements are scoped
by org; platform model metadata is global, not tenant data. Runtime role
cannot create/modify platform catalog, entitlement, published definitions or
credentials. Control DB role is trusted API-only; no untrusted client gets
database credentials. RLS is defense-in-depth, not a defense against service
credential compromise. Security-definer discovery helpers return bounded
authorized scopes, not raw worker credentials.

### Service accounts and custom roles
Service accounts are non-human, project-only machine identities. Each binds
one custom role, with expiry 1–90 days. Tokens are random 256-bit secrets,
encoded with the exact org/project/account IDs and stored only as SHA-256
digests. The route must match before lookup. Constant-time hash comparison.
Return the token only at creation or rotation; Cache-Control no-store.
If issuance response is lost, rotate using current revision. Never retry
creation with a different identity blindly. Secret exposure: revoke immediately.
Rotation invalidates the old secret and increments revision. Revocation is
terminal for that account ID; create a new ID if needed. A role edit changes
subsequent token requests; service accounts cannot obtain admin permissions
through membership, governance endpoints or token claims.

| Method | Path | Authority | Body |
|---|---|---|---|
| GET | P/governance/roles | project admin | offset, limit |
| PUT | P/governance/roles/{id} | project admin | name, permissions[], expectedRevision |
| GET | P/governance/role-bindings | project admin | offset, limit |
| GET | O/audit | org admin | offset, limit (org-level events) |
| PUT | P/governance/role-bindings | project admin | subject, roleId (null unbinds) |
| GET | P/governance/service-accounts | project admin | offset, limit |
| POST | P/governance/service-accounts | project admin | id, name, roleId, lifetimeDays |
| POST | P/governance/service-accounts/{id}/rotate | project admin | expectedRevision, lifetimeDays |
| POST | P/governance/service-accounts/{id}/revoke | project admin | expectedRevision, lifetimeDays=0 |
| GET | P/operations | operate | none |

Create with expectedRevision=0; update with exact current revision. 409 on
stale or duplicate create. Cross-tenant token route/authentication failure
returns 401; valid token lacking permission returns 403. Unknown role ID
returns 404 without searching outside project. 422 for invalid data. Lists
are bounded (limit 1–100; default 50). Audit mutation actor/action/target/revision,
not plaintext tokens or request bodies. See the directory/API reference in §9.

Example create role:
```json
{"name":"order-automation","permissions":["read","operate"],"expectedRevision":0}
```
Create account:
```json
{"id":"11111111-1111-4111-8111-111111111111","name":"order-service","roleId":"22222222-2222-4222-8222-222222222222","lifetimeDays":30}
```
Copy the returned token into a trusted machine secret store, then send only
Authorization: Bearer <token> over TLS.

### Credential management

| Method | Path | Authority |
|---|---|---|
| GET | O/model-providers | organization admin |
| PUT | O/model-providers/{provider} | organization admin |

Configure a separate random 32-byte WION_CREDENTIAL_KEY_BASE64 in API and
Agent.Worker, plus matching WION_CREDENTIAL_KEY_ID. Do not commit it to source.
PUT with `{"expectedRevision":0,"apiKey":"<your-provider-secret>"}`. On rotate,
use existing revision; set apiKey=null to revoke (creates a tombstone so fallback
is denied). API only returns metadata, not encrypted or plaintext data.
Missing vault key rejects secret writes; unknown key ID, corrupted ciphertext,
revocation or decryption failure denies new inference before send. Vault AAD
binds exact org, project, openai, revision and key ID. Use an approved secret
manager for host keys. API and Agent.Worker have key access, other hosts do not
need it. This is local envelope-less AES-GCM, **not** an external Vault/KMS
integration. Rotate provider API keys via CAS; encryption master-key rotation
requires a coordinated drain and re-entering each provider secret. No old-key
retirement until restore drill and re-encryption are completed.


## 5. Model catalog and entitlements

### Data model and authority

| Table | Scope | Immutable | Mutable |
|---|---|---|---|
| execution.platform_model_catalog | platform | model_version, price_version, exact canonical model/price JSON and SHA-256 digests | enabled, revision |
| execution.organization_model_access | organization | org + model_version | enabled, revision |
| execution.project_model_access | project | org + project + model_version; exact price_version FK | enabled, revision |
| execution.published_versions | project | entire version, kind, canonical JSON, digest | none |
| control.platform_model_audit | platform | actor, action, target, revision, timestamp | append only |
| control.audit | org/project | scoped admin event | append only |

One catalog row is an immutable model **version** and its exact immutable rate
card. The logical model family is (provider, model name); a changed rate card
creates a new version identity. No duplicate copies of global registry metadata
per tenant, while project publication snapshots intentionally preserve
identical bytes for immutable deployment reads. Existing version IDs and
price IDs (including original built-ins) are preserved. No secret or
provider credential appears in the catalog or entitlement list.

### Effective access and live check

```mermaid
flowchart TD
    A[Exact pinned model version] --> B{Catalog exists and enabled?}
    B -- No --> DENY[Deny new operation]
    B -- Yes --> C{Organization grant exists and enabled?}
    C -- No --> DENY
    C -- Yes --> D{Project grant exists and enabled?}
    D -- No --> DENY
    D -- Yes --> E{Project provider flag permits?}
    E -- No --> DENY
    E -- Yes --> F[Check live activity, credentials, limits and pinned price]
    F --> G[Transactional fresh reserve and claim]
    G --> H[Preflight then send once]
```

Missing grant = deny; no built-in exception. Catalog enabled is not a tenant
grant. Organization admin may enable only a currently enabled platform version;
project admin may enable only a currently enabled platform version with
enabled parent organization grant. Disabling a parent masks descendants without
changing their local revisions/flags. Reenable a parent restores only still
locally enabled descendants. Do not use parent toggle to override a disabled
child. Revocation is reversible CAS, unlike irreversible deployment revoke.
The mock-only first-tenant seed is an explicit provisioning grant, not a runtime
bypass. Normal new projects do not receive OpenAI or custom rate-card grants.
Bootstrap demo new org/project intentionally receives the two built-in profiles;
repeated bootstrap never restores disabled rows. Existing projects migrated from
1.9 retain both original built-in grants, with their current provider flags
unchanged. Existing custom grant local flags/revisions survive.

All governance mutations acquire an exclusive transaction advisory lock keyed
by model_version. Publish/admission/new claim acquire the same shared lock,
then read live grants. Project-level operations take the existing project-policy
lock before model lock. Shared inference locks do not serialize different
model versions or concurrent authorized claims; rare governance writes do
serialize per exact version. Locks last until DB commit; never span provider RPC.
Runtime preflight rechecks before sends, so already-entered/committed sends
may complete or require reconciliation; revocation is not external cancellation
and does not undo incurred usage. Existing admission/call receipts are returned
on exact replay without a new billable action. No mutable entitlement cache.

### API and Swagger walkthrough

K = /v1/platform/model-versions; O = /v1/organizations/{org};
P = O/projects/{project}. The platform and org catalog list exposes trusted
model metadata for selection, never other tenants' grants, credentials or
usage. Org list includes all platform candidates (missing grant revision 0).
Project list includes that organization's candidates, with local revision 0
for not-yet-granted. enabled means local flag; platformEnabled,
organizationEnabled and effectiveEnabled describe the hierarchy (provider
flags are additionally reflected in P/models). P/models lists built-ins and
up to 100 locally granted versions, provider flag + entitlement and default
indicator. Page the full entitlement list (1–100, default 50) for all entries.

| Method | Route | Authority |
|---|---|---|
| GET | K | platform admin |
| POST | K | platform admin |
| PUT | K/{modelVersionId} | platform admin |
| GET | K/audit | platform admin |
| GET | O/model-entitlements | org admin |
| PUT | O/model-entitlements/{modelVersionId} | org admin |
| GET | P/model-entitlements | read |
| PUT | P/model-entitlements/{modelVersionId} | project admin / org admin |
| GET | P/model-versions | read (alias of project entitlements) |
| GET | P/models | read (provider availability) |

1. Platform admin POST K:
   ```json
   {"provider":"mock","inputUsdPerToken":0.000002,"outputUsdPerToken":0.000004,"cachedInputUsdPerToken":0}
   ```
   Response id is catalog modelVersionId, model contains provider/name and
   priceVersionId, price includes token caps and maximum USD. A duplicate
   exact version returns 409; use GET to discover the existing ID.
   Registration supports only the shipped adapter contracts. Decimal USD per
   **token**, not per million; scale <=12; non-negative, capped at 0.001 USD/token;
   cached rate <= input rate. OpenAI uses shipped conservative floor; review
   actual provider rate contract before enabling; these are configured rates,
   not live provider quotes or guarantees.
2. Org admin PUT O/model-entitlements/{id}:
   ```json
   {"expectedRevision":0,"enabled":true}
   ```
3. Project admin PUT P/model-entitlements/{id} with the same body. The
   transaction copies exact platform model/price bytes into project
   published_versions and verifies both before committing the grant. Existing
   immutable conflicts fail closed; no partial copy or grant.
4. Editor GET P/catalog/examples/order-agent-collaboration, add
   `"modelVersionId":"<id>"` and `"provider":"mock"` to the returned bundle.
   POST P/workflows/validate; publisher POST P/workflows/publish. Deployments
   pin exact version/digest and rate; changing price means new deployment ID.
5. Operator admits and observes a run as in §3.
6. At any tier PUT its exact model ID with
   `{"expectedRevision":1,"enabled":false}`. Successful write returns 204
   and increments local revision; old revision or duplicate create 409, invalid
   422, unapproved/unknown parent 403. Creation is only enabled=true revision 0;
   change existing grant with current positive revision. No DELETE.

Version selection is **per deployment**, not per individual graph node.
Even a tool-only graph pins a provider profile in the current deployment format.
An omitted modelVersionId means the built-in for the requested provider
(or project defaultProvider when provider omitted); this too requires three
grants. The current default is provider-level, not an automatically selected
custom/latest catalog version. Explicit custom versions require selection and
matching provider. New grants/price versions do not alter existing deployments.
Old v1.9 POST/PUT P/governance/model-versions routes are intentionally removed:
a project admin must not create a globally runnable model or price card.
P/model-versions remains a read alias; client code must adopt the new routes.

### Switch to the actual OpenAI adapter (opt-in)

The shipped model is the exact snapshot in DefaultExecutionProfile.RealModelName;
mock and real adapter names, limits and conservative pricing are fixed code
contracts. Test with mock first. Configure Agent.Worker WION_ENABLE_OPENAI=true.
Review the existing provider pricing/contract; choose the built-in model ID
`50000000-0000-4000-8000-000000000002` or a registered real version.
Grant it at both org and project via the above APIs. Enable allowOpenAi in
PUT P/settings using current settings revision; use defaultProvider=openai
only if desired. Set organization-specific credential via
PUT O/model-providers/openai with expectedRevision, enabled and API key (v2.1).
Configure the separate vault key in API and Agent.Worker.

Publish a bundle with provider=openai and selected exact modelVersionId; do
not expect a mock deployment to automatically switch. Select a run budget
sufficient for pinned max token reservations and graph limits; inspect ledger.
Do a small separately authorized real canary; no external provider request is
part of the supplied test suite. The v2.1 host API key fallback is removed. Explicit revoked credentials never fall back. No arbitrary model IDs, URLs, runtime code plugins or dynamic discovery.

## 6. Authoring and durable execution

### Dynamic workflow engine

#### One authoring contract, YAML, C# and HTTP

YAML and C# business definitions use the same WorkflowDefinition / CapabilityDefinition records. A UI can use authenticated draft CRUD and validate/publish APIs. It never edits a published manifest or posts executable C# source. Drafts are mutable by CAS; published versions are immutable.

1. Resolve a capability reference (name@positive version) to exact content ID/digest.
2. Compile a bounded structured DAG (up to 32 nodes; all reachable, no cycles; each referenced predecessor dominates its consumer).
3. Validate input/output schema compatibility, node shapes, switch labels and static maximum agent calls (0–8; count all agent nodes conservatively). Max workflow cost is bounded by the definition and each admitted budget.
4. Persist versions and plan in a single transaction. Same logical name/version with different content fails; publish a new version instead.
5. Admit the run with exact deployment, digest, input and budget. Outbox starts the generic Temporal workflow after commit.
6. The interpreter records the pinned plan once via a control activity. Each node dispatches a known ActivityType on a trusted tenant/pool queue. An active cursor and live lease fence prevent skipping/reordering or injecting input.
7. Complete each node with verified JSON reference plus receipt; atomically advance cursor. End finalizes a verified predecessor output and outcome; no execution of business code from YAML.

#### YAML v1

See definitions/workflows/refund-dynamic.yaml and refund-dynamic-v2.yaml. A separate agent descriptor is in definitions/agents/refund-reviewer.yaml.

| Field | Meaning |
|---|---|
| apiVersion | wionagent.io/v1 |
| name / version | logical immutable identity, positive integer version |
| entrypoint | node ID |
| inputSchema | bounded closed JSON object schema encoded as string |
| maxModelCalls / maxCostUsd | static cap and admitted run-budget ceiling |
| nodes[].id / type | stable step ID; activity, agent, tool, switch, end, parallel, join, map, approval |
| uses | exact registered capability name@version for executable nodes |
| inputFrom | input or earlier dominating executable node ID (whole artifact) |
| next | target for executable nodes |
| field / cases / default | switch on one string property, exact case match, mandatory default |
| outcome | label for end (does not grant business authority) |
| timeoutSeconds / maxAttempts | bounded Temporal activity policy for executable nodes |

Schema subset: closed flat JSON objects, scalar string/int/number/bool properties, required fields and optional string enums. No nested structures, arrays, arbitrary expression/code or loops. Native Signal/Update-backed approvals and exclusive approved-edge mutations supported. Structured fan-out/join and explicit field mapping are supported; see the structured orchestration section. Unknown fields, YAML aliases/tags, overlong docs, invalid graph and incompatible binding fail publication. Model-generated decision is only advice; real action needs separately designed approval/mutation controls.

#### Version and retry semantics

A deployment pins the entire plan, its capability digests and shared model/policy/price profile. Dynamic agent descriptors control instruction and schema; model selection is at deployment level. Mock and explicitly enabled OpenAI are separate deployment IDs. A running workflow never resolves 'latest'. The stable invocation ID is derived from run + node ID; ActivityId is node:<id>; attempts carry separate fences. Completed node receipt is replayed while run active. A model permit is never resent on an ambiguous outcome. Read-only business handlers can be retried; they must not perform writes. Receipt commits precede returning activity result.

Runtime and publisher use the same trusted library; PostgreSQL immutable triggers and RLS supplement the scoped adapter. Do not give tenant users publisher/admin credentials or arbitrary SQL access. Workflow history contains references/metadata, not raw artifact contents.

Tool nodes with a non-read-only capability require mutationApproval referencing the exact direct approval gate and identical inputFrom. See §7.

#### Advanced agent nodes

Optional agentProfile in a published agent definition enables pinned grounding, deterministic
content screening, and one eligible read-only native function. A node may declare memoryFrom
with explicit guaranteed completed predecessors or conversationMemory in a two-node agent/end
workflow. The compiler counts two model slots for a function-enabled node and independently
validates the graph lineage. See §7 for the MAF profile.

### Structured dynamic orchestration

Only generic DynamicWorkflow executes plans. Existing dag-v1/dag-v2 plan encoding retains null-omission for unchanged definitions. New mutationApproval is omitted when null. Temporal workflow type/queue identifiers are unchanged from 1.9; no pre-compatible history replay.

Parallel group: 2–8 independent executable members, same pinned fork input, direct exclusive join. No nested groups. Durable fork receipts activate group; all members drain before join, with unknown outcomes prioritized. A mutation requires an exclusive approved edge and thus is not a parallel member.

Join/map: output object schema plus explicit target/source/field mapping; required field/type/enum validation and dominance. Validated scoped encrypted artifact is written atomically before cursor transition.

Approval: approve/reject + timeout; DB gate deadline 2–86400 seconds; native deterministic timer + durable Signal/Update wakes, then authoritative DB resolution. See durable dispatch below. Exact approved edge/input can enable one declared mutation; no generalized permission to run commands or write tools.

Use definitions/workflows/refund-parallel-approval.yaml and order-approval-mutation.yaml; SDK supports Parallel, Join, Map, Approval and MutationTool. No untrusted code, arbitrary graph loops or dynamic assembly loading.

### Business SDK

The SDK is a developer-facing authoring + typed business handler package, **not** a Temporal wrapper. Review modules/Business.OrderManagement for the complete example. SDK depends on Definitions plus Runtime.Abstractions for typed activity scope/result contracts, not PostgreSQL / Temporal / MAF.

- Implement IBusinessModule.ConfigureDefinitions to register workflow and capability descriptors. Use WorkflowBuilder for fluent declarations.
- Implement IBusinessActivity<TInput,TOutput> for trusted read-only C# business handlers. Register via module.ConfigureServices using AddBusinessActivity with exact handler key.
- Register the same module at the privileged definition-publisher composition root and Activity.Worker composition root. Deploy worker code before publishing a workflow referencing its handler.
- For an agent, publish an immutable descriptor (instruction, input and output schema); the generic Agent.Worker executes MAF through the metered GatewayChatClient. Agent code need not create a bespoke Temporal worker.
- Register trusted tool descriptor and keyed implementation. For a mutation use ReadOnly=false and MutationTool with exact approved gate; see §7.
- Publish SDK or YAML; both go through the same compiler. SDK definitions are build-time code, not downloaded/untrusted plugins. Handler deployment/version compatibility remains a release responsibility; changing behavior requires a new handler/capability version.

ControlPlane.Api exposes the code-registered catalog, persistent drafts, immutable publication and deployment management. It must not become a runtime data source for mutable definitions.

See §3 for exact commands and the DSL above.

#### Example: declare a workflow using the SDK

```csharp
definitions.Add(new WorkflowBuilder("refund-dynamic", 1, OrderInput, "lookup")
    .Budget(1, 1m)
    .Activity("lookup", Lookup.Reference, "input", "advice")
    .Agent("advice", Advisor.Reference, "lookup", "route")
    .Switch("route", "advice", "decision", "review",
        new() { Value = "eligible", Target = "eligible" },
        new() { Value = "ineligible", Target = "ineligible" })
    .End("eligible", "advice", "eligible")
    .End("ineligible", "advice", "ineligible")
    .End("review", "advice", "requires-review")
    .Build());
```

The SDK supports Parallel, Join, Map, Approval and MutationTool methods; see definitions/workflows/refund-parallel-approval.yaml and structured orchestration above for semantics.

This is the actual declaration in the sample module; the matching YAML publishes identical plan bytes. Lookup and Advisor are declared capability descriptors; a class implementing the read-only order lookup is registered separately. The SDK deliberately does not grant handlers direct access to IModelGateway or raw artifact SQL.

Optional AgentProfile is supported to agent definitions and AgentWithMemory / AgentWithConversation
to WorkflowBuilder. Both YAML and SDK compile the same guardrails; no runtime plugin loading.
See §7 and the order-agent-*.yaml examples for the supported profile.

### Durable Dispatch Worker and native Temporal notifications

#### Independent scaling

Workflow.Worker polls Temporal workflow and control activities only. Agent, Tool and Activity workers remain separate pools. DurableDispatch.Worker is a BackgroundService, not a Temporal poller. It consumes PostgreSQL outbox start/cancel/approval messages and reconciles terminal projections via Temporal Describe. It receives WION_DISPATCH_TOKEN, independently provisioned and authorized; the workflow credential cannot claim dispatch work.

Outbox claims use scoped SKIP LOCKED and short fenced leases. Sequence number is allocated while holding the run lock; start precedes notifications and cancel. Only the exact lease may acknowledge or retry; expired leases may be claimed by a replica. Workflow IDs and admission memo verify duplicate start. Cancel targets the mapped engine run. Projection claims also use SKIP LOCKED and a bounded separate fenced lease, so replicas do not concurrently Describe the same row within the lease. Failed projection lease is reclaimable after expiry. No SQL transaction is open while awaiting Temporal RPC.

Scale these pools independently: agent/tool by queue latency and provider quotas, workflow by workflow task execution/schedule latency, dispatcher by pending outbox age and projection lag. More replicas still share DB and Temporal capacity. A worker crash does not imply a new workflow; lease, retries and durable state handle recovery. No claim of tested production throughput.

#### Approval lifecycle

1. Workflow starts a short open activity creating gate, exact review artifact binding and authoritative DB deadline.
2. Workflow sets pending gate and waits using native Workflow.WaitConditionAsync with deterministic timer, no recurring polling RPC or open activity.
3. Operator commits first valid approve/reject under run lock **and the outbox notification in the same transaction**. The approval API selects signal or update via useUpdate. Same command+decision deduplicates; conflicting command, canceled or late gate rejects.
4. Dispatcher resolves notice from durable approval and lease. Signal handler sets a bounded wake flag; Update handler returns a bool acknowledgment. Update ID is stable command UUID; signal handler deduplicates the repeated notice. Neither payload carries decision or grants authority.
5. Resolve activity rechecks DB state, deadline and scoped receipt. Timeout comes from DB clock; a small timer handles clock skew; spurious wake-ups may re-arm timer (bounded to 32 checks). Only committed DB decision selects the next pinned route.
6. If worker or dispatcher is offline, decision stays durable. A native timer eventually resolves the DB decision even if notification has not arrived. Closed/canceled engine notification can be acknowledged without a new send. Update delivery may time out while no worker is polling; the outbox retries using the same ID.

Temporal message visibility and ACK semantics: command success means durable DB commit, not Update response. A native Update's result is only "matched active gate" on the workflow, not a business approval outcome. For user-facing synchronous APIs, expose command/receipt status and wait with bounded timeout rather than holding a DB transaction.

Only trusted service identities may access Temporal namespace; direct untrusted signals cannot choose routes, but could cause extraneous wake-ups, so deny external direct Temporal access. Native message passing semantics:
https://docs.temporal.io/encyclopedia/workflow-message-passing

## 7. Agent runtime and tools

### Advanced agent runtime

Strict agents use their original one-call profile when agentProfile is absent. New authority
is immutable capability content, pinned by capability hash and deployment. No provider SDK bypass,
unbounded function loop, native history write, arbitrary CLR code, model-selected URL or mutation.

#### Lifecycle

1. Dynamic step preparation validates cursor, exact input, worker lease and pinned schema.
2. MafAgentInvoker checks live model permission and input shape; opt-in AgentContentPolicy screens decoded JSON.
3. Native AIContextProvider calls IAgentContextReader. The PostgreSQL implementation independently
   verifies scope, deployment, capability, source lineage and live document access, then creates
   encrypted run evidence; it reads only completed predecessor outputs and/or a pinned conversation snapshot.
4. Native context is an additional User-role message. MafChatGuardrailMiddleware validates the
   actual merged messages, rebuilds a canonical system/user pair, and rejects SDK-added authority.
5. GatewayChatClient saves the exact wire input, chooses deterministic slot IDs (0 or 1), and asks
   IModelGateway. Gateway independently reconstructs the authorized wire from input, pin and context,
   rechecks policy, reserves from run/project/org budgets, then sends once and accounts for usage.
6. For read-only-function profiles, slot 0 returns a strict JSON intent. Native AIFunction invokes
   IToolInvoker with the original authorized order input, never model-provided arguments. Slot 1
   consumes the confirmed tool receipt; each slot has a separate billable claim, artifact and ledger.
7. Native agent middleware checks the exact final candidate, schema, deterministic content policy,
   required citation and fresh snapshot. DynamicStepJournal independently checks final receipt,
   output schema, policy, live document ACL, and function/intent receipts.
8. Temporal finishes the declared workflow. Conversation memory advances only in the end-node
   transaction with accepted output and valid consent/expiry. No memory write in SDK callbacks.
   Temporal history contains IDs, routing metadata and refs, not plaintext memory, documents or prompts.

#### Grounding

The local curated knowledge catalog is defined at publish time (agentProfile.knowledge).
Each entry has a stable ID, positive version, non-sensitive text (max 768 UTF-8 bytes);
at most four per profile. It is independently published as a content-addressed knowledge
version and same ID/version cannot be republished with different bytes. Deployment-specific
execution.knowledge_access carries digest and live enabled ACL, under tenant RLS. Published
documents are intentionally non-sensitive public/business reference content, stored as canonical
publication JSON; per-run evidence copies and model wire artifacts are encrypted.
Live access is checked before context, model claim, function claim, model dispatch and output acceptance.
No cache of ACL. Closure follows explicit input/mapping/memory lineage.

requireCitation: true requires the output schema to contain a required string citation,
matching one knowledge ID and version actually admitted, e.g. refund-policy@1. It does NOT
prove entailment or factual groundedness. No embeddings, vector database, dynamic web retrieval,
or paid verification calls; full retrieval and semantic evaluation remain extension points.
For a real sensitive document store add subject/document ACL and encrypted content at ingestion.

#### Guardrails

Native context/chat/agent middleware and independent gateway/journal enforce bounded JSON,
schema, exact role/content/options, selected tool and input, known output artifact, and citation.
The opt-in content screen examines decoded keys/string values: common English instruction override
phrases, system/developer markup, bearer/API key patterns and email. Regex timeout fails closed.
This lightweight heuristic is not complete injection, DLP, or PII protection. No implicit redaction
or output rewrite; rejection preserves already incurred usage. Trusted instructions remain separate
from task/evidence data. Authorization is a DB-bound policy, not a prompt heuristic.

#### Memory & collaboration

- Run memory: agent profile allowRunMemory and DAG node memoryFrom specify at most three guaranteed
  completed predecessor-agent nodes. Memory uses exact encrypted output refs under the same run,
  not candidate outputs or arbitrary subject IDs. Prior claims are unverified data. No loops or
  recursive agent invocation; A2A collaboration is a pinned DAG handoff sharing the run budget.
- Conversation memory: agent profile allowConversationMemory and one explicit conversationMemory
  node in a two-node agent/end workflow. Operator creates/deactivates the deployment-bound
  conversation namespace, attesting consent. Explicit conversation GUID at admission, not in agent
  input. Seven-day expiry, one latest accepted output pointer. Admission pins previous revision/ref,
  even under concurrent runs; retries read the same snapshot. CAS advances only at successful
  terminal finalization; concurrent loser has a durable skipped state, not another inference.
  Revoke removes latest pointer and disables recall/write, including new admission. This is
  operator-scoped local demo consent, not end-user authentication/authorization. Audit references
  are retained under original artifact retention (30 days), not a right-to-erasure implementation.
  No cross-deployment recall, semantic memory, multi-turn autonomous session, cross-tenant sharing,
  or automatic extraction. End-user subject binding and deletion workflow belong to Control Plane.

#### Native function integration

The pinned profile permits exactly one of two trusted read-only lookup connectors (HTTP or MCP).
Compiler checks the tool descriptor, schema compatibility, dependency pin and two-slot budget.
Model slot 0 may return only {"tool":"lookup_order"}; native Microsoft.Extensions.AI AIFunction
invokes the same external IToolInvoker used by workflow tool nodes. It is called explicitly inside
native chat middleware, not FunctionInvokingChatClient or vendor-native tool_calls. No tool args
from model, arbitrary calls, parallel function requests or mutation route registration in Agent.Worker.
The DB independently checks intent receipt before tool claim, confirmed tool receipt before slot 1,
and both receipts before step acceptance. Tool output is untrusted and screened before model egress.
Read-only connector still uses send-once, not arbitrary retry; unknown state requires reconciliation.

Stable slot IDs preserve existing slot 0 identity from v1.5; slot 1 uses the same invocation with
a new deterministic call/input/output identity. The maximum number of graph agent slots is
validated at compile time (at most eight run-wide); claim checks run count and dollar limits.
Each provider attempt reserves fresh budget, and replay never sends. Missing/unknown receipts fail closed.

References: https://learn.microsoft.com/dotnet/api/microsoft.agents.ai.aicontextprovider ;
https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.aifunction.invokeasync .

### Tool Integration & mutation policy

#### Registration and execution

The declarative workflow references a capability name@version. The trusted business module registers capability descriptors with input/output schemas, immutable handler key, and ReadOnly flag. The compiler pins them into the published plan. Tool.Worker composition root registers keyed IToolInvoker implementations; the current closed catalog is orders.lookup-tool.v1 (local), orders.http-lookup.v1, orders.mcp-lookup.v1 and orders.record-review.v1 (mutation). UI/authoring API cannot supply an arbitrary tool descriptor, endpoint, method, header or MCP name. A new connector requires trusted registration and a worker release followed by publication.

Runtime.Infrastructure service layout:
- Tools/Policy: exact approved gate/input verification under run lock.
- Tools/Persistence: scoped send claim, receipt confirmation, operator projection.
- Tools/Connectors: origin configuration, bounded HTTP transport, MCP protocol, IToolInvoker.

The input is an immutable scoped artifact. Each claim is matched to current fenced activity, active run, exact manifest digest, cursor, capability version, prepared input and fixed handler key. On mutation, require all the following:
1. Compiler: tool descriptor ReadOnly=false, direct exclusive APPROVE edge from the named approval node, same input source, reject and timeout cannot reach mutation. Other edges cannot target it; no parallel mutation group.
2. Runtime: manifest permits mutation, current step has the same input ref as the approval receipt, exact completed gate route, DB approve command before authoritative deadline.
3. Tool worker must opt in using WION_ENABLE_MUTATIONS=true (default false). Pin and live authorization checked before committing the send permit.
4. Stable action key is tenant/project/run/invocation. It is sent as Idempotency-Key. Remote API must provide durable idempotency semantics for production; local send-once cannot establish remote exactly-once.

The run lock serializes policy, dispatch claim, cancellation and competing attempts. No SQL transaction spans an external call. Confirmed response must match bounded JSON and the pinned output schema. Save encrypted artifact + confirmation atomically; step journal independently verifies receipt and artifact before accepting successful output. If worker dies, timeout, response is malformed, cancellation or transport error occurs after claim, no new call is sent. A dispatching or unknown receipt leads to needs_reconciliation (even when canceled). Existing confirmed receipt can be reused while run active.

Unknown outcomes need authoritative connector-specific evidence and an operator investigation. The API exposes run tool receipts and pending tools; its reconciliation endpoint accepts immutable operator-attested outcome/evidence digest after terminal run and sender expiry. It does NOT automatically verify remote proof, change the receipt, release, resubmit or retroactively fabricate outputs. The recorded review demo's in-memory dictionary is illustrative, not a durable business ledger.

#### HTTP transport

Trusted host configuration WION_CONNECTOR_BASE_URL (origin only), optional WION_CONNECTOR_TOKEN bearer secret. HTTPS required except explicit WION_ALLOW_LOCAL_HTTP=true with loopback or the local connector-demo service. Fixed registered POST paths; no redirects, cookies or system proxy, pooled HTTP client, 3-second connect / 10-second total operation bounds, 16 KiB response, strict UTF-8/JSON, reject unexpected status or media type. JSON schema checked on both input and output. No arbitrary URL from agent or workflow; production needs network egress allowlist, strict DNS/network policy, credential broker and certificate/identity management. Do not deploy the same handler version with inconsistent endpoint configuration across replicas. Rotate credentials through trusted deployment, not user-provided fields.

#### MCP

Implements a deliberately pinned **2025-06-18 Streamable HTTP JSON response subset**: initialize, verify negotiated version/tools capability, notifications/initialized, then tools/call using a configured tool name; validate JSON-RPC version/id/error, use structuredContent only. Session ID is carried in subsequent calls and request header specifies protocol version. Each logical invocation uses a bounded independent handshake. No arbitrary discovery or untrusted tool descriptions; no SSE transport, server-initiated requests, stdio, OAuth discovery, session re-use, or MCP mutation registration. Unsupported response types fail closed. Supports only the registered read-only MCP tool in this release. The adapter sends a bounded best-effort DELETE for the negotiated session ID; cleanup failure does not resend the tool or replace its response.

Official protocol references:
- https://modelcontextprotocol.io/specification/2025-06-18/basic/transports
- https://modelcontextprotocol.io/specification/2025-06-18/server/tools

Opt-in MAF agent profiles permit one registered read-only function with exact original input, metered intent, confirmed tool receipt and a second metered model slot. Agent.Worker has no mutation route. Standalone dynamic workflow mutation remains the only write path. See §7.

Disabling worker mutation opt-in blocks acquisition of new send permits; already committed receipts (including pending/unknown claims) remain readable for retry and recovery. It does not revoke an external request already sent.

## 8. FinOps, reliability and security

### Monthly cost governance

P/finops/monthly and O/budget/monthly: GET accepts month=YYYY-MM-01 (UTC current
month default); PUT admin only with:
```json
{"month":"2026-12-01","limitUsd":100,"expectedRevision":0}
```
Set monthly cap for current/upcoming 24 months (null = unlimited for that
month). Configure future months explicitly; no implicit recurring budget
template. A missing row is revision 0, unlimited, zero balance. Once ledger
events create row, use revision 1 or later. Cannot lower limit below held +
spent. Month is based on PostgreSQL UTC claim timestamp, not run creation or
settlement. A pending call carries its hold into historical reconciliation.
Historical usage ledger is retained. Do not reset lifetime caps. Each
model reservation must fit run + project lifetime + org lifetime + project
month + org month, or entire transaction rolls back. Reconciliation can exceed
cap if actual provider usage exceeds quote; record actual and block lifetime
accounts for review. This is a cost control plane, not a billing/invoicing system.

GET O/budget/monthly/projects lists scoped cost allocation per project (bounded
offset/limit, includes zero-use projects). No model content or billing evidence
is exposed by summaries. Existing run ledger endpoints retained.

### Operational authorization

GET P/operations requires operate, revalidates operator worker credential and
returns capped counts/oldest timestamps of active runs, pending/dead outbox
entries and pending model receipts. Inspect actual run or use reconciliation
APIs for detail. Use existing project settings admissionsEnabled=false for
emergency pause (new runs only); disable model provider or platform/org/project entitlement
for new model dispatch, disable mutations for new mutation dispatch. Use run
cancellation to stop work, and reconcile ambiguous external calls afterwards.
Hard deletion, organizations/groups invitations and full archive lifecycle
are intentionally not added.

### Reliability and performance

#### Atomicity and idempotency
Run = (org, project, run ID). Invocation ID is stable across activity attempts; call ID stable across retries. Never include Temporal attempt in billing identity. Activity fence is distinct from model dispatch fence and from outbox lease fence. All external sends occur outside DB transactions. Reserve + claim + ledger are atomic; finalization/settlement likewise. Use configured HTTP client pooling with no automatic application retry, explicit response bound and deadline; MAF has no direct provider bypass.

A successful run requires accepted admission, verified applicable capability receipts and accepted artifact finalization. A model receipt success need not imply successful agent output (schema guard may reject). Liability is tracked even if output fails. Partial usage is not interpreted as zero.

#### Budget
Per-run, project and org caps; monotonic spent and outstanding reservations. Exact immutable rate card pinned at publication; claim uses that price. UTC monthly caps and claim-month attribution apply in addition to lifetime caps; no daily caps or automatic recurring template. Upward rounding at 8 decimals. Known charge over reservation is accounted and blocks future sends; not silently clamped. For dispatch ambiguity the full hold stays until operator reconciliation. Provider/network internals are not exactly-once; local send permit guarantees no automatic second dispatch.
 
#### Performance
Bounded Npgsql pool (16 per worker), bounded Temporal worker slots (workflow finalizer 8, tool 8, agent 4), activity heartbeat every 3 sec, transient infrastructure retries max 3, cache up to 128 immutable verified snapshots, batched version read, short DB transactions, one provider call per reserved slot (two slots only for opt-in function profiles), no extra model recovery calls. Per-process concurrency is NOT cluster-wide throttling. DB authorization checks intentionally occur multiple times; benchmark DB latency and contention before adopting invocation-snapshot optimization. Org budget row serializes cross-project reservations: load test before partitioning. Dispatcher and projection are separately fenced in the independent host; add fairness/lag metrics and tune capacity before production.

#### Tool receipt and notification
External tool commits one send permit before I/O. Ambiguous result never resends. DB gate and notification outbox commit together; message payload cannot decide routes. Independent dispatcher and projection leases bound duplicate work. See §§6–7.

Agent context and wire revalidation is intentionally redundant across MAF and independent gateway/journal boundaries. Consent memory advances with compare-and-swap in the terminal transaction; no inference retry when a concurrent turn wins. Revoked document ACL is never cached. These checks are correctness-first; no latency or throughput benchmark is claimed.

## 9. API reference

### Route inventory

P = /v1/organizations/{org}/projects/{project}
O = /v1/organizations/{org}

| Verb | Path | Permission |
|---|---|---|
| POST, GET | /v1/organizations | platform creator / authenticated visible list |
| GET, PUT | O | visible / org admin |
| GET, POST | O/projects | visible projects / org admin |
| GET, PUT | O/members | org admin |
| GET, PUT | O/budget | org admin |
| GET, PUT | P | project read / admin |
| GET, PUT | P/members | project admin |
| GET, PUT | P/settings | read / project admin |
| GET | P/models | read |
| GET, PUT | P/finops/budget | read / project admin |
| GET | P/audit | read |
| GET | P/finops/runs/{run}/ledger | read |

All workflow/agent authoring, draft, catalog, deployment, run, approval,
reconciliation and conversation endpoints retain their suffix under P.
Status and creation URLs are scoped. Swagger is authoritative for request DTOs.
Membership revocation is checked per request, and admin writes lock the
organization row and recheck actor under lock. No implication that an already
authorized run stops automatically. Audit rows are immutable; directory changes
record action, actor, target and timestamp. Detailed old/new values and
membership subject audit payload are future work.


### Control Plane HTTP API v1

All business endpoints require scoped bearer identity. Swagger UI (/swagger/index.html) is enabled explicitly via WION_SWAGGER_ENABLED. OpenAPI JSON at /swagger/v1/swagger.json. API requests capped at 64 KiB, duplicate JSON properties and unknown fields rejected; no arbitrary paths, endpoint URLs, CLR types or credentials from workflow bodies.

| Method and route | Role | Behavior |
|---|---|---|
| GET /healthz | anonymous | Process liveness |
| GET /v1/organizations/{org}/projects/{project}/catalog/capabilities | read | Registered agents, activities, tools |
| GET /v1/organizations/{org}/projects/{project}/catalog/workflows | read | C# SDK registered workflow definitions |
| GET /v1/organizations/{org}/projects/{project}/catalog/examples | read | Embedded demo names |
| GET /v1/organizations/{org}/projects/{project}/catalog/examples/{name} | read | Complete authoring request |
| GET /v1/organizations/{org}/projects/{project}/catalog/versions[?kind&offset&limit] | read | Immutable versions, metadata |
| GET /v1/organizations/{org}/projects/{project}/catalog/versions/{id} | read | Published canonical definition |
| POST /v1/organizations/{org}/projects/{project}/workflows/import-yaml | editor | Strict YAML to JSON authoring bundle (no publish) |
| POST /v1/organizations/{org}/projects/{project}/workflows/validate | editor | Validate and compile |
| POST /v1/organizations/{org}/projects/{project}/workflows/publish | publisher | Publish supplied bundle immutable |
| GET /v1/organizations/{org}/projects/{project}/drafts[?kind&offset&limit] | read | Nonarchived drafts, metadata |
| GET /v1/organizations/{org}/projects/{project}/drafts/{id} | read | Draft revision and JSON; archived allowed for inspection |
| PUT /v1/organizations/{org}/projects/{project}/drafts/workflows | editor | Create (expectedRevision=0), update (positive revision) |
| PUT /v1/organizations/{org}/projects/{project}/drafts/agents | editor | Create or update agent descriptor |
| DELETE /v1/organizations/{org}/projects/{project}/drafts/{id}?expectedRevision=... | editor | Archive draft (not deployed versions) |
| POST /v1/organizations/{org}/projects/{project}/drafts/{id}/validate | editor | Validate specific workflow revision |
| POST /v1/organizations/{org}/projects/{project}/drafts/{id}/publish | publisher | Publish locked workflow and exact agent revisions |
| GET /v1/organizations/{org}/projects/{project}/deployments[?offset&limit] | read | Dynamic deployment metadata/access |
| GET /v1/organizations/{org}/projects/{project}/deployments/{id} | read | Manifest and live enabled flag |
| POST /v1/organizations/{org}/projects/{project}/deployments/{id}/revoke | publisher | Irreversible denial; no change to existing manifest |
| GET /v1/organizations/{org}/projects/{project}/deployments/{id}/knowledge | read | Exact knowledge ACL metadata |
| POST /v1/organizations/{org}/projects/{project}/deployments/{id}/knowledge/{document}/revoke | publisher | Revoke exact knowledge version on deployment |
| POST /v1/organizations/{org}/projects/{project}/runs | operator | 202 durable admission + status URL |
| GET /v1/organizations/{org}/projects/{project}/runs[?offset&limit] | read | Bounded run projection |
| GET /v1/organizations/{org}/projects/{project}/runs/{id} | read | Run snapshot, spend/holds, revision |
| GET /v1/organizations/{org}/projects/{project}/runs/{id}/output | operator | Exact accepted artifact only; unavailable on rejected/in-flight runs |
| GET /v1/organizations/{org}/projects/{project}/runs/{id}/steps | read | Step receipts |
| GET /v1/organizations/{org}/projects/{project}/runs/{id}/tools | read | Tool receipts |
| POST /v1/organizations/{org}/projects/{project}/runs/{id}/cancel | operator | Durable cancellation |
| GET /v1/organizations/{org}/projects/{project}/runs/{id}/approvals | read | Gate states |
| POST /v1/organizations/{org}/projects/{project}/runs/{id}/approvals/{node}/decision | operator | Durable decision + Signal/Update outbox |
| POST /v1/organizations/{org}/projects/{project}/conversations | operator | Attest consent, open explicit conversation |
| GET /v1/organizations/{org}/projects/{project}/conversations/{id} | operator | Consent/expiry/revision metadata |
| POST /v1/organizations/{org}/projects/{project}/conversations/{id}/revoke | operator | Revoke |
| GET /v1/organizations/{org}/projects/{project}/reconciliation/models | operator | Pending model calls (bounded) |
| GET /v1/organizations/{org}/projects/{project}/reconciliation/tools | operator | Pending tool outcomes (bounded) |
| POST /v1/organizations/{org}/projects/{project}/reconciliation/runs/{run}/models/{call} | operator | Settle measured usage + evidenceId |
| POST /v1/organizations/{org}/projects/{project}/reconciliation/runs/{run}/tools/{node} | operator | Operator outcome attestation |
| GET /v1/organizations/{org}/projects/{project}/finops/budget | read | Project budget only (no other projects) |
| GET /v1/organizations/{org}/projects/{project}/finops/runs/{run}/ledger | read | Scoped ledger deltas, price version (no evidence/payload) |
| GET /v1/organizations/{org}/projects/{project}/audit | read | Append-only draft/publication/revocation audit |

"read" means any authorized built-in project role or an explicit custom read permission. Queries default limit 50/max 100, offset capped 10000; offset pagination is a bounded demo, upgrade to keyset for large volumes. Some special execution projections use existing fixed bounds.

#### Payloads and errors

Use Swagger's generated schemas. AuthoringRequest: {workflow, agents:[], agentDrafts:[], provider:"mock", modelVersionId: optional UUID}. AgentDraft pins {id,revision}, never latest. YAML import {workflowYaml, agentYaml:[], provider}.

DraftWrite: {id,expectedRevision,definition}; workflow uses AuthoringRequest, agent uses CapabilityDefinition. RevisionRequest {expectedRevision}. Approval {commandId,decision:"approve"|"reject",useUpdate:false}; cancel {commandId}; consent {conversationId,deploymentId,consentAttested:true}; model settlement {inputTokens,outputTokens,cachedTokens,evidenceId}; tool settlement {outcome:"confirmed_effect"|"no_effect",evidenceId}.

HTTP 201 created, 200 query/validate/publish, 202 admitted, 204 command committed. 400 invalid transport JSON; 401 missing/invalid identity; 403 unauthorized/inactive project or policy; 404 absent scoped resource; 409 conflict/stale revision/invalid runtime state; 422 validation; 503 dependency unavailable. ProblemDetails uses stable code/title, not raw provider or database detail. Transport binding errors may return standard status/problem details. Never interpret a 202/204 as completion of an external effect.

The direct publication endpoint supports compatibility/demo; a real UI should use draft and explicit revision. Publication audit and DB writes atomic. Retry of published draft revision returns the same deployment; direct republish returns same ID and logs another publication event. New definition content needs new business version. No mutable definitions in Temporal history.

## 10. PostgreSQL deployment and upgrade

### Script inventory

The fresh-install directory has four logically grouped, ordered SQL files
instead of eleven historical fragments. Original DDL statements remain in
dependency order (including compatibility ALTERs), with clearly labeled
sections. No destructive flattening or rewriting of prior deployment bytes.
Run via migration owner with ON_ERROR_STOP, not runtime/control credentials.

| File | Purpose |
|---|---|
| 001-execution-foundation.sql | Core run/receipt schema, budget, published versions, encrypted artifacts, leases, durable outbox, scoped roles/RLS |
| 002-workflow-runtime.sql | Dynamic steps, fork/join and approvals, HTTP/MCP/tool receipts, context and conversation memory, reconciliation |
| 003-control-governance.sql | Drafts/audit, organizations/projects, membership/settings, worker templates, roles, service accounts, credentials, monthly budgets/topology |
| 004-model-catalog.sql | Transactional global catalog/backfill, organization/project entitlements, exact FK/pin invariants, grants, platform audit |
| 005-provider-connections.sql | Organization credentials, project adapter flags and MCP registry/OAuth state (v2.1) |

Eligibility leverages primary-key indexes on catalog version, org+model,
org+project+model, and compound version/price FK and unique index. Eligibility is one indexed
three-table existence query; no N+1 reads on the eligibility path, no cached revocation. Existing
partial indices for pending receipts/outbox and active runs stay intact.
Every script is intended to be applied once, not idempotent rerun; PostgreSQL
init directory only executes for a new empty volume. Fresh init must not be
used against existing production data. Separate trusted owner from
non-owner runtime and control DSNs. Change all local passwords for real
deployments and keep the API and worker network private.

### Existing v1.9 database — offline upgrade

1. Confirm source version and schema (all old 001–011 applied). Backup the
   database and Temporal history/state; retain encryption keys and secrets.
   Freeze admissions and mutations. Drain running histories and active
   activities, stop API/dispatcher/all workers and bootstrap. Keep ambiguous
   receipts/holds; do not manually release spent/reserved amounts.
2. Test the migration on a restored isolated copy. Run **only**:
   ```bash
   psql -v ON_ERROR_STOP=1 "$MIGRATION_DSN" -f deploy/postgres/004-model-catalog.sql
   ```
   Here MIGRATION_DSN is a libpq connection URI or connection string for the
   migration owner, not the Npgsql application DSN. Owner must be able to read
   every scoped tenant (BYPASSRLS). No need to execute 001–003 on v1.9 data.
3. Transaction seeds the two original built-in canonical versions, imports
   existing custom registered rate cards using their unchanged IDs/digests,
   verifies every corresponding project snapshot and price, renames
   model_registry to project_model_access (retaining project grants,
   revision, RLS and FKs), grants built-ins to already seeded projects, and
   backfills parent org grants using bool_or of preexisting project flags.
   Missing or inconsistent immutable pins abort the entire migration. No
   rewrite of deployments, run IDs, price versions, receipt or ledger rows.
4. Review imported global pricing metadata with platform governance: v1.9
   project-owned rate cards become **global catalog candidates** visible to
   org administrators; only migrated existing projects are granted access.
   If rates are business-sensitive, review/disable catalog candidates before
   resuming. No credentials or artifact content is globalized.
5. Deploy all v2.0 hosts together; run bootstrap only as the normal deployment
   provisioner (no grant resurrection). Verify list/grants, exact old
   deployment digest and price IDs, preserved budget totals, pending
   reconciliation, Swagger/readiness, one mock canary per pool/shard.
   Reconfigure clients using the new model API paths (§5); resume admissions.
6. Rollback: v1.9 binaries expect execution.model_registry and will not work
   against the renamed schema. Restore coordinated pre-upgrade database and
   compatible Temporal state/history + v1.9 binaries if migration fails before
   reopening. After reopening, prefer a tested forward correction: restoring
   old state may lose new receipts or repeat external effects. Do not simply
   rename the table back or delete ledger rows.

Earlier releases must first follow their own migration procedures to v1.9;
direct pre-1.9 upgrade is not supplied or validated here.

Read-only verification (owner, offline):
```sql
SELECT model_version, price_version, enabled, revision
FROM execution.platform_model_catalog ORDER BY model_version;

SELECT p.org, p.project, p.model_version, p.enabled AS project_enabled,
       o.enabled AS org_enabled, m.enabled AS platform_enabled
FROM execution.project_model_access p
JOIN execution.organization_model_access o USING (org, model_version)
JOIN execution.platform_model_catalog m USING (model_version, price_version)
ORDER BY p.org, p.project, p.model_version;

SELECT kind, month, sum(reserved_usd), sum(spent_usd)
FROM execution.monthly_budgets GROUP BY kind, month ORDER BY kind, month;
```

The upgrade smoke in tests/smoke/upgrade-v19-to-v20.sh creates disposable
real v1.9 data and upgrades it using the same script, checks old pins,
receipt replay, monthly hold/settlement and all three demos.

## 11. Testing and validation
### Active test projects

| Project | Responsibility |
|---|---|
| WionAgent.Workflow.UnitTests | No infrastructure: compiler invariants, deterministic pin/serialization, schema/graph/approval rules, agent profile, guardrail and context wire validation, YAML rejection |
| WionAgent.Runtime.UnitTests | Pure runtime policy, crypto, price cards, capacity gates and telemetry |
| WionAgent.Execution.E2E.Tests | Actual Temporal server, PostgreSQL transactions/RLS, five real .NET worker processes, local HTTP/MCP connector, mock provider and real Control Plane HTTP process |

Within tests, organize by behavior (Compiler, Serialization, Scenarios), not by source class. Keep DTO construction in Fixtures; database, process lifecycle, polling and tenant setup in Infrastructure. Each test gets a fresh run ID; worker-disruptive tests share a nonparallel xUnit collection. Each fixture uses a newly provisioned tenant. Always bound observation waits. Every critical test asserts durable database outcomes, not only the Temporal close status.

### Coverage

| Scenario file | Checks |
|---|---|
| SequentialGraphTests, ParallelGraphTests | Invalid edges, pins, cycles, incompatible schemas, graph limits, group ownership, partial/crossing branches, deterministic plan ordering, mapping visibility |
| MutationGraphTests | Mutations require explicit approval edge, same approved input, pinned mutation kind; reject unsafe branches and bypasses |
| ApprovalGraphTests, YamlTests | Invalid decision routes/deadlines, strict deserialization and deterministic definition format |
| DynamicWorkflowTests | Both sequential branches, pinned tool+agent, valid concurrent join and output projection, invalid input never schedules |
| IdempotencyTests | Eight concurrent duplicate admissions, conflicting input/budget/deployment, stable republish and immutable version |
| WorkerRecoveryTests | Actual process kill after committed claim (single and parallel), workflow worker offline during admission/cancel and during approval |
| BudgetAndFaultTests | Insufficient and competing budget reservations, unknown provider outcome, schema-invalid output, all siblings journaled |
| ApprovalTests | Approve/reject, repeated command, competing decisions, timeout and late rejection, cancellation |
| ConnectorTests | HTTP/MCP actual transport, exact approval, default deny, duplicate decision, unknown receipt, cancellation and worker kill/recovery, operator attestation without retry |
| TemporalNotificationTests | Native Signal/Update history, outbox recovery, competing dispatcher claims, forged notification not authorization |
| AuthorityAndReceiptTests | Early member/join denied, stale fence, same run UUID in another tenant |
| AdvancedAgentTests | Native context/function middleware, HTTP/MCP handoff, grounding ACL revocation, prompt injection and PII rejection, shared budget, forged tool intent, bad citation, unknown second inference, kill during second dispatch |
| ConversationMemoryTests | Real persisted memory, rejected output never advances pointer, revoke, concurrent CAS winner |
| ControlPlaneDraftTests | Swagger UI/OpenAPI, all embedded examples, strict import, roles, CAS, audit, revoke, stale agent pin and foreign tenant |
| ControlPlaneRunTests | HTTP duplicate admission, accepted output, ledger, native approval and cancel |
| ControlPlaneConsentTests | HTTP memory consent/recall/revocation, knowledge revoke and immutable manifest |
| ControlPlaneReconciliationTests / ControlPlaneToolReconciliationTests | HTTP model and tool reconciliation, conflicting evidence, no resend |
| AuthoringApiTests | 401, authenticated validate/publish, identical deployment ID, invalid graph 422, duplicate body 400 |

### Run

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore
dotnet test tests/WionAgent.Workflow.UnitTests --no-build --no-restore
dotnet test tests/WionAgent.Runtime.UnitTests --no-build --no-restore
# Starts isolated PG and Temporal using compose.test.yaml (not the demo):
bash tests/run-e2e.sh
# Rerun against an initialized isolated test DB:
WION_TEST_INITIALIZE=false bash tests/run-e2e.sh --filter FullyQualifiedName~WorkerRecoveryTests
# Destroy ONLY this disposable E2E environment and its anonymous volumes:
docker compose -f compose.test.yaml down -v
```

The initial setup refuses an existing execution schema; opt in with WION_TEST_INITIALIZE=false only after correct migration. Test-only defaults are local credentials. E2E is skipped by plain dotnet test without explicit WION_TEST_E2E=true. For infrastructure started manually, configure WION_TEST_ADMIN_CONNECTION, WION_TEST_CONNECTION (non-owner runtime role), WION_TEST_TEMPORAL_ADDRESS and optional WION_TEST_TEMPORAL_NAMESPACE; then use WION_TEST_E2E=true and WION_TEST_INITIALIZE=true only on empty disposable DB. See [tests/README.md](../tests/README.md).

HTTP-only smoke in tests/smoke exercises the running demo Compose API. Worker-disruptive tests are xUnit real process tests.


#### Governance regression matrix

| Scenario | Invariant |
|---|---|
| ModelEntitlementTests | Platform admin only, no child grant above parent, cross-org/project isolation, parent revoke cascade, built-in model no bypass, explicit OpenAI grant plus provider setting, concurrent CAS, parent revoke before claim, invalid grant/input, platform audit |
| ModelGovernanceTests | Immutable rate card and exact actual cost, project disable and exact admission replay, disable after admission, separate encrypted credential vault |
| ServiceAccountTests | Scoped token and expiry, wrong secret, live custom permissions, rotation CAS, revoke, no admin escalation |
| MonthlyBudgetTests | Concurrent sibling claims, no overspend, project/org UTC cost summaries |
| WorkerTopologyTests | Disjoint shard assignments and mismatch fail-closed |
| MultiTenantControlPlaneTests | Identical IDs across orgs, membership revoke, last admin, quota CAS, live provider flag and mutation policy |
| Upgrade smoke | Actual v1.9 DB with custom price pin and disabled grant revision, settled and pending receipts / monthly balances; verify DB grants/RLS, migrate, reconcile exactly once, run all three HTTP demos, check Swagger and probes |

```bash
bash tests/run-e2e.sh --filter FullyQualifiedName~Scenarios.Governance
WION_TEST_DISPOSABLE_UPGRADE=true WION_TEST_V19_ROOT=/path/to/built/v1.9 \
  bash tests/smoke/upgrade-v19-to-v20.sh
```

The upgrade uses fresh temporary native PostgreSQL/Temporal directories,
free-port preflight, explicit local credentials, and built Debug solutions.
Never point it at a real database. Configure PG_BIN, PG_SHARE, TEMPORAL_BIN
if native binaries are not in the standard paths. For CI, run restore/build,
both unit projects, full real-infrastructure E2E and upgrade smoke before
publishing. Plain dotnet test skips E2E unless explicitly enabled.
Historical v2.0 evidence: [validation-v2.0/README.md](validation-v2.0/README.md). Current preview validation limits: [validation/README.md](validation/README.md).

## 12. Operations and production readiness

Version 2.0 retains the 1.9 production candidate safeguards; it is not a certified managed platform.
Local Compose uses disposable PostgreSQL and Temporal dev-server SQLite; never
use it as production persistence. No UI. Use actual managed PostgreSQL and a
production Temporal cluster/namespace (or Temporal Cloud), HTTPS ingress,
private routing and service identities. Validate disaster recovery and load
before traffic.

### Configuration and trust

- Set WION_PRODUCTION=true on API and all five worker hosts. It enforces shared
  mode, non-demo pool token, no host owner credentials, no local HTTP connector
  bypass/shared OpenAI fallback, PostgreSQL SslMode=VerifyFull and Temporal TLS
  for workers. API requires WION_AUTH_MODE=oidc, no legacy routes.
  Supply WION_CONNECTION and WION_CONTROL_CONNECTION (only API) with independent
  non-owner roles/passwords, verified CA/host. Release process alone holds
  migration owner DSN. Ensure the DB roles have NOBYPASSRLS and no DDL privileges.
- OIDC: trusted HTTPS authority and audience; verify stable non-reassigned sub,
  signed token expiration; use IdP MFA and enterprise lifecycle. Platform admin
  subjects explicitly configured. WION_SWAGGER_ENABLED=false outside controlled
  access; API uses bearer tokens, not an SPA/session or IdP login implementation.
- Temporal: TEMPORAL_ADDRESS, TEMPORAL_NAMESPACE, TEMPORAL_TLS=true.
  TEMPORAL_ROOT_CA_FILE optional custom trust root. Authentication: one of
  TEMPORAL_API_KEY (managed service) or TEMPORAL_CLIENT_CERT_FILE +
  TEMPORAL_CLIENT_KEY_FILE (mTLS), depending on cluster configuration.
  No insecure fallback. Configure authorization/network policies server-side.
  Transport/auth settings compiled against locked Temporal .NET SDK 1.23.0;
  actual external TLS/authenticated handshake requires environment validation.
- Use distinct random worker token per pool, artifact key and credential key
  via trusted secret manager; no demo values. Encrypted data still accessible
  to privileged application hosts. RLS guards scoped data paths, does not defend
  against total compromise of service DB credentials. Shared fleet trust is
  intentional, stronger dedicated tenant deployment can be designed separately.
- Rotate and revoke external credentials using documented drain/reconciliation.
  Secrets, provider bodies, artifact JSON and raw prompts must not be logged.

### Configuration reference

Secrets must be injected from a trusted deployment mechanism. Do not put real
values into source, examples, Swagger scripts or diagnostics.

| Variable | Host | Purpose |
|---|---|---|
| WION_ADMIN_CONNECTION | bootstrap/migration only | owner connection for trusted schema and initial provisioning |
| WION_CONNECTION | runtime workers, API | wion_runtime scoped DB connection; pooling enabled, reset on return |
| WION_CONTROL_CONNECTION | API | wion_control publisher/administrative connection |
| WION_ARTIFACT_KEY_BASE64 / WION_ARTIFACT_KEY_ID | execution hosts, API, bootstrap | 32-byte AES-GCM artifact key and key ID |
| WION_CREDENTIAL_KEY_BASE64 / WION_CREDENTIAL_KEY_ID | API and Agent.Worker | separate 32-byte provider credential vault key; required for project secret writes/use |
| WION_AGENT_TOKEN, WION_TOOL_TOKEN, WION_ACTIVITY_TOKEN, WION_WORKFLOW_TOKEN, WION_DISPATCH_TOKEN | corresponding worker + bootstrap | exact pool credential; bootstrap initializes templates |
| WION_OPERATOR_TOKEN | API + bootstrap | trusted scoped run/operator credential |
| WION_BOOTSTRAP_LOCAL_MEMBERS / WION_BOOTSTRAP_ADMIN_SUBJECT | bootstrap | local demo seeding or verified first admin subject |
| WION_ORG_ID / WION_PROJECT_ID | bootstrap / dedicated test mode | seed or explicitly dedicated scope; not shared fleet tenancy selector |
| WION_ORG_BUDGET / WION_PROJECT_BUDGET | bootstrap | initial lifetime limits, default 100 / 50 USD |
| WION_AUTH_MODE | API | local demo or oidc; production requires oidc |
| WION_OIDC_AUTHORITY / WION_OIDC_AUDIENCE / WION_PLATFORM_ADMIN_SUBJECTS | API | verified HTTPS issuer, audience, semicolon-delimited platform admin subjects |
| WION_API_*_TOKEN | API (local only) | synthetic role-specific bearer credentials |
| WION_LEGACY_PROJECT_ROUTES | API | test-only unscoped routes; false in production |
| WION_SWAGGER_ENABLED / WION_METRICS_ENABLED | API | controlled access to OpenAPI and process metrics |
| TEMPORAL_ADDRESS / TEMPORAL_NAMESPACE | worker hosts | server endpoint + namespace |
| TEMPORAL_TLS / TEMPORAL_ROOT_CA_FILE / TEMPORAL_API_KEY or TEMPORAL_CLIENT_CERT_FILE + TEMPORAL_CLIENT_KEY_FILE | worker hosts | approved TLS/auth configuration |
| WION_WORKER_MODE / WION_WORKER_SHARD_COUNT / WION_WORKER_SHARD_INDEX | worker hosts | shared mode, stable operator-assigned shard topology |
| WION_WORKER_PROBE_PORT | worker hosts | internal liveness/readiness/metrics listener |
| WION_MODEL_HOST_CONCURRENCY / WION_MODEL_PROJECT_CONCURRENCY | Agent.Worker | process-local model admission limits, default 4 / host limit |
| WION_ENABLE_OPENAI | Agent.Worker | explicit actual-provider adapter opt-in (default off for local Compose) |
| WION_CREDENTIAL_KEY_BASE64 / WION_CREDENTIAL_KEY_ID | API and workers | org/provider and project/MCP bound vault (v2.1) |
| WION_CONNECTOR_BASE_URL / WION_CONNECTOR_TOKEN | Agent.Worker, Tool.Worker | trusted registered connector routing/credential, not workflow-controlled |
| WION_ENABLE_MUTATIONS | Tool.Worker | infrastructure write-tool opt-in; project policy + approval also required |
| WION_ALLOW_LOCAL_HTTP / WION_MOCK_FAULT | local demo/tests only | loopback HTTP and deterministic injected provider failures |
| WION_PRODUCTION | API + workers | enable existing production guard; set true on approved actual infrastructure |

Local Compose passes defined defaults for a disposable example. For customized
concurrency settings or production-specific networking/secret injection, use
deployment-specific environment configuration. No hidden live model discovery.

### Fleet topology and scaling

One API; separate Deployment for each of workflow, activity, agent, tool,
durable dispatch. Replica workers in a pool/shard poll the same queues.
Each host uses one runtime Npgsql pool and one Temporal client, with bounded
per-project pollers. A global DB topology stores count 1–16 per pool; each
project hashes to stable shard (md5 of scoped UUIDs, first byte mod count;
not a security hash). Discovery validates exact template token, topology,
index and assigned grants. Each shard supports at most 64 project assignments;
overflow fails provisioning (503), not silent truncation. Task queues/history
identities unchanged regardless of shard. Different pools may choose different
shard counts.

Start with count=1/index=0; use replica scaling first. For larger tenants:
1. Pause admission and drain **every** affected pool replica; maintain minimum
   polling across unaffected pools, verify pending work and unknown receipts.
2. Migration owner updates execution.worker_pool_topology.shard_count only
   after checking existing assignments per prospective shard (<=64).
   Example query:
   ```sql
   SELECT execution.project_shard(org,project,4) AS shard, count(*)
   FROM execution.worker_credentials
   WHERE pool='agent' AND enabled GROUP BY 1 ORDER BY 1;
   ```
   `UPDATE execution.worker_pool_topology SET shard_count=4 WHERE pool='agent';`
3. Deploy a separate replicated host group for every index 0..3, same matching
   count, pool token. Missing shard means its projects have no pollers.
   Shared temporal worker exits on topology mismatch; dispatch marks not ready.
4. Verify per-shard assignments, queue age, canary runs for each shard and
   resource budgets; resume admission.

Not online rebalancing. No job redistribution or sharding of workflow history.
Per-project active-run cap is database-enforced; local model gate caps host
WION_MODEL_HOST_CONCURRENCY (default 4) and per-project
WION_MODEL_PROJECT_CONCURRENCY (default same; set <= host cap, e.g. 2).
Bounded two-second wait, no leaked permit on cancellation, exact claim still
authoritative. Fairness is best-effort process-local, not a cluster-wide RPM/
TPM limiter. Capacity-limited calls fail before send; workflow policy decides
whether/how to retry safe work. Dispatcher retains bounded parallelism (4
projects, 16 commands per cycle). Multiply DB pool/HTTP and in-flight model
limits by replica count; use PgBouncer only with session pooling/RLS reset
semantics verified.

Scale on Temporal task schedule-to-start latency, age/backlog and capacity,
not only CPU. K8s example in deploy/kubernetes is CPU HPA fallback template
(2–8 replicas) with resource requests/limits, probes, PDB and 60s termination
grace. Real queue metrics adapter, Prometheus scraping and HA sizing require
your cluster. Graceful shutdown allows pollers 30s to complete; abrupt crash
is recovered by existing Temporal activity retry and fences. Never assume a
dead worker's model call was unbilled.

### Observability

API /healthz liveness; /readyz checks both scoped DB connection/schema grants
with bounded timeout. API readiness deliberately does not require Temporal
availability: durable outbox can accept work during short Temporal outage.
Monitor backlog and disable admissions if operational SLO exceeded.

Workers: set WION_WORKER_PROBE_PORT=8081, internal HTTP listener /healthz,
/readyz and /metrics. Readiness requires recent successful assignment/dispatch
cycle, not proof every queue is healthy. A mismatch/failed cycle removes
readiness; no liveness dependency on DB/Temporal. Bind only to internal network
and restrict ingress to probes/monitoring. /metrics contains process totals only
and is opt-in at API via WION_METRICS_ENABLED=true; private access required.
Counters: http_ok/rejected/error, activity_ok/error, model_ok/rejected/
unknown/replay, budget_denied, dispatch_ack/retry/dead, assignment_error.
Sum durations are monotonic per process; use rate/increase after restarts.
Native Meter also records duration histogram (seconds).
Project /operations returns backlog/pending/dead / oldest timestamps with
capped counts. Avoid adding tenant IDs, raw content or secret values to labels.

Native ActivitySource and Meter name `WionAgent.Execution`. API W3C trace parent
saved on admission (not part of run fingerprint); after activity authorization,
consumer span starts from saved parent. ModelGateway children follow current
activity. No trace tags containing subject/resource identifiers. Not a full
Temporal history tracing interceptor; existing telemetry spans are outside
deterministic replay. To export, attach approved OpenTelemetry .NET automatic
instrumentation in deployment (not bundled), configure:
```text
OTEL_SERVICE_NAME=wionagent-agent
OTEL_EXPORTER_OTLP_ENDPOINT=https://your-collector
OTEL_DOTNET_AUTO_TRACES_ADDITIONAL_SOURCES=WionAgent.Execution
OTEL_DOTNET_AUTO_METRICS_ADDITIONAL_SOURCES=WionAgent.Execution
```
Keep HTTP request/response body/header capture disabled, review automatically
captured URL/DB tags, and secure OTLP transmission. Prometheus endpoint works
without OTel; actual OTel collector pipeline unverified here.
Prometheus alert starter rules under deploy/operations; tune thresholds per
environment. SLO candidates (not measured): API availability 99.9%, p95
admission <500ms under stated workload, outbox oldest pending <60s during
healthy dependencies, no duplicate provider send from a committed claim.
Monitor unknown receipts separately from failed workflow/business outcomes.

### Incident runbook

| Symptom | Action |
|---|---|
| Active runs queue up / worker die | Check worker /readyz, topology, Temporal queue/pollers, DB connectivity; scale same shard/queue; do not create new workflow IDs |
| API 429 | Retry only idempotent command with same ID/revision after backoff; investigate client load and DB connections |
| Model timeout/unknown | Preserve hold; inspect pending receipts and provider usage; reconcile verified evidence using existing endpoints. Never blindly resend or assume zero |
| Budget denial | Check lifetime & monthly org/project/run cap; approve CAS budget change if authorized; never reset usage ledger |
| Credential revoked/corrupt | No fallback; rotate provider secret through CAS and verify preflight; already-dispatched calls require reconciliation |
| Model or ancestor entitlement disabled | New publish/admission/claim denied. Old output/receipt remains available. To change rates, publish a new version |
| Outbox dead | Inspect Temporal workflow identity and external effects; reconcile operator intent. Do not force resend dead mutations |
| PostgreSQL outage / restore | Freeze admission/mutation, restore consistent DB and Temporal snapshots; compare manifest digests, run IDs, outbox, ledger and unknown receipts |
| Emergency stop | Disable admissions, provider or registered version and mutations in project settings; cancel affected runs. Stop pool only if needed. Preserve holds |

### Production acceptance (required before go-live)

- [ ] Actual OIDC issuer/access-token claim integration, permission/abuse testing
- [ ] TLS CA/mTLS or managed Temporal API key integration, verified PostgreSQL TLS
- [ ] Real model small-budget canary with reviewed current price card and billing evidence
- [ ] Secret manager, credential/artifact master-key rotation, backup/restore and retention
- [ ] Worker versioning/old history replay and coordinated drain, restore failover test
- [ ] Load and soak: multi-tenant noisy-neighbor, DB lock/CPU, queues and provider quotas
- [ ] K8s network/RBAC/probes/HPA, scrape alerts, OTLP pipeline and on-call verification
- [ ] Service account expiry review; admin role/credential audit and external security review
- [ ] Automated cluster-wide provider RPM/TPM, recurring budgets, compliance/retention and
      organization IdP groups/invitation lifecycle as needed

References: https://docs.temporal.io/best-practices/worker ;
https://docs.temporal.io/encyclopedia/detecting-activity-failures ;
https://learn.microsoft.com/en-us/dotnet/core/diagnostics/metrics-instrumentation ;
https://opentelemetry.io/docs/zero-code/dotnet/configuration/ ;
https://kubernetes.io/docs/concepts/workloads/pods/probes/ ;
https://kubernetes.io/docs/concepts/workloads/autoscaling/horizontal-pod-autoscale/ .

## 13. Engineering decisions and roadmap

### Accepted architecture decisions

| ID | Decision | Why / tradeoff |
|---|---|---|
| ADR-01 | Separate control and execution planes; vertical slices for control | Changes to authoring/IAM do not enter deterministic Temporal workflow. More explicit contracts and boundaries. |
| ADR-02 | Generic compiled DAG, immutable manifest; YAML/C# declarative | Reproducible versioned history and validation before execution; bounded DSL rather than arbitrary user code. |
| ADR-03 | Temporal durable workflow and independent Postgres outbox | External delivery is at least once; stable identity/fences support recovery, not a distributed atomic transaction. |
| ADR-04 | Postgres transactional FinOps and receipt authority | Reserve/send/settle boundaries protect billing; ambiguous calls retain holds instead of pretending exactly-once remote I/O. |
| ADR-05 | Multi-tenant shared fleet with composite scope/RLS | Efficient resource sharing; DB service accounts are trusted, explicit quotas and shard bounds needed. |
| ADR-06 | MAF native context/middleware + restricted gateway | Native MAF extensibility with independent authorization, schema, grounding/receipt checks and cost controls. No hidden retry/function invocation. |
| ADR-07 | Global immutable catalog + organization/project live grants | Governance owns approved models, projects choose only entitled versions. Immutable model/price bytes preserve reproducibility; global shared lock per version coordinates rare revocations with claims. |
| ADR-08 | Fresh SQL consolidated; offline additive v1.9 migration | Simpler installation and documentation without changing deployed history; upgrade must stop older hosts. |

### Work remaining before production (not added by v2.0)

Production Hardening discussed previously is intentionally deferred in this
release; current security gates and operational templates are retained.

| Priority | Work | Exit criteria |
|---|---|---|
| P0 | Security review, actual OIDC, TLS, external secret manager/KMS | Scoped permissions, abuse/cross-tenant tests, credential/crypto rotation drill |
| P0 | Managed Temporal and Postgres HA/PITR, backup and restore | Restore both stores and encryption keys; reconcile usage and external side effects; measured RPO/RTO |
| P0 | Load/soak, queue-aware autoscaling, distributed provider quotas | Measured p95/p99, noisy-neighbor controls, DB/poller/connection budgets, no duplicate sends |
| P0 | Worker versioning and canary/replay | Compatibility and rollout/rollback drills with actual production histories |
| P0 | Observability and alerts | Secure metrics/OTLP pipeline, SLO dashboards, on-call and incident exercise |
| P1 | Billing/export, recurring budget rules, provider reconciliation | Period and evidence rules, authoritative provider cost reports |
| P1 | IdP groups/invitations, project archive and data lifecycle | Explicit revocation/drain, retention, subject consent/deletion and compliance |
| P1 | New model providers / richer catalog contracts | Tested adapter, pinned model and schema constraints, price/capabilities, real and mock canaries |
| P2 | UI (user-owned) | Organization/project selectors, platform catalog and grant screens, authoring/run and FinOps UI |
| Later | Semantic retrieval, enterprise evaluation/guardrails, advanced memory | ACL/lineage, injection/DLP evaluation, retention and measurable quality/cost |

### Changes in 2.0

- Global immutable model/rate card catalog with platform admin control.
- Organization and project entitlement with explicit parent grants, CAS,
  scoped queries, live gates for built-ins and custom versions and audit.
- Exact 1.9 migration and updated API demo; no new production hardening.
- Consolidated SQL, coherent current documentation and regression evidence.

Release numbering is a source/package milestone; HTTP API namespace remains
/v1 and deployed Temporal task queue names/types stay unchanged.
