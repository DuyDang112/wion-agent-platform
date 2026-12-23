# WionAgent Control Plane Web architecture

The Angular 21 console is a standalone browser application served under `/console/`. It presents scoped Control Plane data and commands for workspace selection, project operations, draft authoring, immutable publication and run execution. [Product plan](../../docs/ANGULAR-UI-PLAN.md)

The Angular source lives in `src/ControlPlane.Web`. Docker builds it independently
from the backend host. The standalone and OIDC browser harnesses live under
the Control Plane's test directory. [Browser tests](../ControlPlane/Tests/Browser)

## Code boundaries

| Area | Responsibility |
| --- | --- |
| `src/app/app.routes.ts` | Lazy routes, session guard and scoped ID validation. |
| `src/app/core/auth` | OpenIddict browser session, state cleanup, safe post-login destination and token lifecycle. |
| `src/app/core/http` | In-origin API bearer interceptor and typed loading/result/failure states. |
| `src/app/core/routing` | URL ID validation and route builders for organizations/projects and API paths. |
| `src/app/core/workspace` | Typed directory/access adapter and the layout-owned current tenant context. |
| `src/app/layout` | Responsive shell with a shared top bar, scoped sidebar navigation and session/account actions. |
| `src/app/features/authoring` | Agent and workflow drafts, example/YAML sources, workflow topology, exact revision pins, compiler validation and publication. |
| `src/app/features/execution` | Deployment manifest and live access, stable admission, run status, approvals, receipts, accepted output and usage ledger. |
| `src/app/features/reconciliation` | Project operator queues, usage settlement, tool attestation and explicit recovery of uncertain submissions. |
| `src/app/features/auth`, `directory`, `project` | Session screens, workspace selection, project overview and operations. |
| `src/app/features/governance` | Scoped membership, project roles and bindings, service accounts, and project settings. |
| `src/app/features/platform`, `models` | Platform catalog and audit, organization providers, and scoped model entitlements. |
| `src/app/features/connections` | Project HTTP connection versions, operation metadata, publication, and live state and credentials. |
| `src/app/features/tasks` | Task drafts, declarative definitions, publication and version permissions. |
| `src/app/features/catalog` | Registered workflow and capability browsing, immutable version reads and digest comparison. |
| `src/app/features/mcp` | Project MCP registry, reviewed tool discovery and sync, grants, and authorization callback. |
| `src/app/features/finops` | Lifetime and UTC monthly budgets, organization project costs, and tenant audit. |
| `src/app/shared/ui` | Presentational brand, icon and status components. |
| `src/styles.css` | Shared light theme, UI primitives and imports for self-hosted Geist and JetBrains Mono. Layout and feature styles load through this external stylesheet. |
| `src/app/shared/workflows` | Read-only dependency view for workflow drafts and immutable deployment plans. |

## Browser session

The console uses `wionagent-web` with Authorization Code and S256 PKCE. `oidc-client-ts` holds tokens in memory and retains temporary protocol transaction state in `sessionStorage` under `wion.console.oidc.`. A full reload requires a new authorization round-trip and can reuse the issuer session. The callback removes its query string before opening the target route. Internal return URLs go through a route allowlist. An expired or rejected token clears the session and routes to the welcome screen with the scoped destination. The interceptor scopes bearer headers to relative `/v1/` calls and ignores a late `401` if its token has already been replaced.

Sign-out obtains an antiforgery token from the Identity console interaction endpoint and posts a native form to `/connect/logout`. Identity revokes sessions for the subject and returns to the registered `/console/welcome`. The console uses `GET /v1/identity/me` to show the Identity shortcut when the existing Identity policy permits it. [Session](src/app/core/auth/console-session.ts) · [Auth page](src/app/features/auth/auth-page.ts) · [Identity provisioning](../IdentityPlane/Identity.Api/IdentityBootstrap.cs)

## Tenant context and read contracts

`ConsoleContext` belongs to the mounted console layout. It derives `{org, project}` from the router and resolves directory metadata and permissions from `GET /v1/access`, `GET /v1/organizations/{org}/access` and `GET /v1/organizations/{org}/projects/{project}/access`. The first route projects the current human and platform admin flag. Scoped routes return the corresponding directory entry and the existing authorization policy decisions. They accept the verified actor from middleware, reusing live membership and the immutable project scope. The project access route is scoped and goes through the active-project filter.

Navigation between projects cancels in-flight reads and clears the old context. The shell revalidates every 30 seconds while visible, when the tab returns to the foreground and on explicit refresh. Successful scope reads drive feature data and permission-based navigation. A denied scope replaces its view and associated data. Independent tokens and service-account routes continue through the existing backend authorization. [Access endpoints](../ControlPlane/Modules/Governance/Governance.Features/Features/Access) · [Context state](src/app/core/workspace/console-context.ts)

The current workspace list uses bounded offset pagination. The project view has scoped budget, policy and recent-run metadata. Operations uses the project operator projection. Sensitive content and accepted workflow output stay behind their existing HTTP permissions.

## Workspace provisioning and membership

Workspaces uses the platform admin projection for organization creation. The organization page uses its own admin projection for rename and project creation. Project Overview uses project admin for rename. Creation sends a client-generated ID and an initial USD budget, then opens the confirmed scope. An ambiguous response keeps the exact request in the form for a scoped lookup or deliberate retry. Rename compares `expectedName` with the server and preserves the proposed name when the user needs to review a newer baseline.

The organization and project `/members` routes are lazy and included in the post-login destination allowlist. Each route uses its matching admin projection before listing or changing direct membership. The API uses a bounded list and accepts a known human subject with a built-in role. Removal sends a null role after confirmation. The console re-reads membership and live access after writes. The server enforces the last organization administrator guard. Changes and form state are scoped to the mounted view. [Directory commands](src/app/features/directory/directory-commands.ts) · [Membership API](src/app/features/governance/membership-api.ts)

Project administration adds the lazy `/roles`, `/service-accounts` and `/settings` routes under the selected project. The routes use the live project admin projection and the same post-login destination validation. Custom roles accept the four project permissions and use `expectedRevision`. Binding a human subject uses the selected role ID, and unbinding sends null. The role picker reads a bounded page from the current project.

The account list contains metadata. Creation and rotation display the returned token in the current view until dismissal, navigation, or loss of admin access. An ambiguous issuance is resolved against account metadata and a new explicit rotation can issue a replacement token. Rotation and revocation send the selected account revision. Project Settings sends the loaded `revision` and preserves the user's changed fields for review against newer server settings after conflict. The application displays the policy persisted by Control Plane and admission continues to enforce the live policy. [Project governance API](src/app/features/governance/project-governance-api.ts)

## Model catalog and provider policy

The platform catalog shows exact model and price version IDs, immutable rates and bounded audit history. Registration sends the supported adapter contract and USD rates per token. Toggle writes change enable state at the displayed revision. The organization and project `/model-entitlements` lazy routes show their live grant layers and use the local revision for writes. Project readers can see the projection and project admins can change project grants. Project Settings supplies the separate provider policy flag. The displayed effective grant is the conjunction of the grant layers.

The organization `/model-providers` lazy route uses the org admin projection. It displays revision, enabled state and credential presence. The input holds the new secret until submission, dismissal or scope exit. A submitted secret goes directly to the scoped write and the input is cleared. The list and error messages use metadata. On ambiguous results or stale revisions, the form reads current metadata before another attempt. Provider availability and credential decryption remain live checks at the applicable server admission and worker boundaries. [Model API adapter](src/app/features/models/models-api.ts) · [Platform catalog](src/app/features/platform/platform-page.ts)

## HTTP connections and operations

The lazy project routes `/connections` and `/connections/:id` use the
layout's live project access and the same post-login destination allowlist.
Readers can browse connection and operation metadata. Project administrators
can import connection YAML into the JSON editor and independently publish
the resulting definition. The Control Plane validates declarative fields and
enforces operator-configured origins and OAuth token routes.

The connection version page returns immutable version IDs, numbers, digests,
origins and authentication types. Its connection revision, enabled state and
bound credential version ID come from one live connection projection. The
operation page matches both the connection ID and selected version ID and
returns immutable operation pins. Both reads use bounded, ordered pagination.

State and credential commands use the loaded connection revision. Rotation
uses the explicitly selected immutable version. Revocation uses the bound
version ID, even when another version is selected. The password field clears
on submission, and commands reread metadata after success, conflict or an
ambiguous response. The runtime checks live connection state and credential
binding for pinned tasks. [Console adapter](src/app/features/connections/http-connections-api.ts) · [Resources slices](../ControlPlane/Modules/Resources/Resources.Features/Features/Http)

## Declarative tasks

The project `/tasks`, `/tasks/new` and `/tasks/:id` routes use the live
project access projection. The list combines the bounded `kind=task`
draft query with the published task catalog. The editor opens the shared
draft detail and retains its working copy during a revision conflict.
Editors import YAML and validate the working definition. Saving compares
the loaded revision, and publishers confirm the saved revision.

The HTTP editor chooses a connection, its immutable version and one of
that version's published operations from the paged HTTP metadata. It
writes the exact `name@version` references into the definition, which also
holds typed mappings and schemas. The server resolves those references to
immutable IDs and a digest. The same editor accepts rule, decision,
transform and validation definitions through the task DSL.

The published task list shows the version ID, digest and permission
revision. Project admins grant or revoke an exact declarative version
against its loaded revision, then reread the projection. The workflow
editor explicitly picks a published task version and saves its ID and
digest in `taskVersions`. The server requires pins to match the tasks
used by the workflow and checks live permission at admission and dispatch.
[Task adapter](src/app/features/tasks/tasks-api.ts) · [Draft list slice](../ControlPlane/Modules/Definitions/Definitions.Features/Features/Drafts/ListDrafts)

## MCP registry and authorization

The lazy project `/mcp` route mounts only while the project admin projection
permits it. It reads bounded server, connection and tool metadata, and uses
connection or permission revisions for writes. Connection credentials enter
through password fields and are cleared on submission. Tool discovery displays
both schemas. An admin confirms read-only behavior and chooses a name and
version. Sync sends the reviewed schemas and discovery revision so the Control
Plane can reject schema drift before it commits the new version. Grants apply
to the individual published tool, and existing versions remain visible.

For an external OAuth server, register the exact Console HTTPS callback
`/console/mcp/callback` with the provider and set the same URI on the server
record. The Control Plane validates the operator's endpoint and redirect
allowlists and exact OAuth route. Begin uses the selected bearer connection
revision. The Console opens the returned authorization URL in a separate
window without an opener. The callback removes query and fragment before router
startup and forwards the response over a same-origin channel bound to the
pending state. The signed-in project tab submits complete once through its
scoped API and rereads connection metadata on success or uncertainty. The
Control Plane performs the exchange and stores the credentials. The pending
browser state lives in memory for at most five minutes.
[MCP adapter](src/app/features/mcp/mcp-api.ts) · [Resources slices](../ControlPlane/Modules/Resources/Resources.Features/Features/Mcp)

## FinOps and tenant audit

The organization `/budget` and `/audit` routes use the org admin projection. The project `/finops` and `/audit` routes use project read permission, with budget writes reserved for project admin. Both sets of routes use the layout's live access context matched against router parameters. A new scope remounts the view. A new month remounts the monthly budget and allocation panels and resets their local state.

Lifetime updates send the saved `expectedLimitUsd`. Monthly writes send the selected UTC month and the loaded `expectedRevision`. The month travels as `YYYY-MM-01`, and a null limit displays as an uncapped month. When a write conflicts or cannot be confirmed, the view reads the saved budget and retains the edit for explicit review. The server checks spend plus reserved usage against the proposed limit at commit.

Budget and ledger adapters preserve the decimal text of USD values for display. Budget updates write the validated decimal as a JSON number without converting it through a JavaScript number. Organization allocation and audit use bounded offset pages. Audit renders committed actor, action, target, time and optional revision. [FinOps adapter](src/app/features/finops/finops-api.ts) · [Decimal JSON](src/app/core/http/decimal-json.ts)

## Project catalog and published versions

The project routes `catalog`, `catalog/versions` and `catalog/versions/:id`
are lazy views using the layout's live project `read` projection. The same
routes are accepted as post-login destinations. Catalog reads registered
capabilities and workflow definitions from Definitions. The published list
uses Deployment's bounded `kind`, `offset` and `limit` query. Deployment
details link directly to the workflow version and each pinned capability.
Authoring links to the catalog in the current project.

Version detail renders the server definition and digest. Comparison reads
a second exact version ID under the same project and displays both
formatted definitions with their digests. Formatting preserves JSON number
tokens. Scoped state is cleared on scope exit and the server authorizes
each read. [Catalog adapter](src/app/features/catalog/catalog-api.ts) ·
[Published version endpoint](../ControlPlane/Modules/Deployment/Deployment.Features/Features/Versions/CatalogEndpoints.cs)

## Draft authoring and publication

The scoped `workflows` and `agents` routes render paged draft lists and a document editor. The preview presents declared dependencies from the entrypoint, with labeled cases, branches and joins. Nodes without a dependency order appear under Unordered steps. The server compiler validates the definition. YAML imports go through the compiler-facing Control Plane endpoint. An imported agent becomes a separate draft when the editor saves and pins it. The workflow records each pin as `{id, revision}` together with the provider and explicit model version choice. Existing embedded agents stay part of their saved bundle.

The typed forms update individual fields in the full JSON source. The draft
adapter preserves unedited number tokens, nested DSL fields and embedded
agents on save. Agent options page through active `drafts?kind=agent` and
pin the displayed revision. Model options page through scoped
`model-entitlements` and pin the chosen model version. Workflow options can
filter the page by provider, with pagination based on the server page.
Archived drafts remain inspectable with read-only fields.

The editor keeps local edits in memory and uses the last loaded `expectedRevision` for save, validation, publication and archiving. A conflict leaves the working copy visible. The user can compare server content, load it, or explicitly save their edits against the newer revision. Updating a pin is a separate action. The server compiles the exact saved revision during validation and publication and records the deployment on publish. The UI uses separate `read`, `edit`, `publish` and `operate` projections. [Authoring API adapter](src/app/features/authoring/authoring-api.ts) · [Draft API](../ControlPlane/Modules/Definitions/Definitions.Features/Features/Drafts)

## Deployment and execution

The Runs list sends optional `status` and `deploymentId` to `GET P/runs`
using the current project route and session. Deployment matches an exact UUID.
The Deployment slice applies both predicates to the scoped read before
ordering by creation time descending, then run ID ascending, and paging.
Live `read` access, active-project checks and RLS apply to the existing
`RunSummary` response. The status values come from the durable run projection.

The form keeps filters in memory. Apply and Clear reset the page. Switching
projects or losing read access resets the form and cancels outstanding reads.
The view requests 13 rows to show a page of 12 with a Next indicator. Page
navigation moves focus to the results heading. Run links use the current
project. [ListRuns slice](../ControlPlane/Modules/Deployment/Deployment.Features/Features/Runs/ListRuns)

Deployment pages consume the published manifest as-is, including the canonical PascalCase fields. They display the dependency view with exact workflow, capability, model and price pins. The admission form builds scalar fields from the pinned closed-object input schema and checks the budget. The server checks live policy and validates the complete request. A confirmed `202` opens the run identified by the confirmed scoped status URL.

Each admission creates one `runId` and keeps its input and budget in memory until the outcome is known. After an ambiguous response, the user checks that ID. A scoped `404` permits a deliberate resend of the same payload. Cancellation retains one `commandId` for that view and continues observing the durable run state. Scope or permission loss removes protected actions and associated state.

The run page polls server state and receipt projections every four seconds while visible. Its timeline follows the returned receipt order and exposes invocation IDs, attempts, parallel activations and timestamps. Automatic polling stops after 60 reads, on terminal state or on a failed read, and the user can refresh manually. The usage ledger is paged separately. The accepted artifact is fetched on explicit request for a completed run with `operate` access and is displayed only in the mounted view. [Execution API adapter](src/app/features/execution/execution-api.ts) · [Run API](../ControlPlane/Modules/Deployment/Deployment.Features/Features/Runs)

The Approvals panel reads the run's gate projection with project `read` access
on each successful run refresh. It displays the API state, UTC deadline and
decision. Project operators decide pending gates using the default Signal
dispatch. The panel rereads the gate after each command and checks the
projected `commandId` and decision against the submitted intent. If a response
is ambiguous and a fresh read shows the gate is still pending, the user can
explicitly retry the same decision with the same `commandId`. That intent lives
in the mounted run view while the user has `operate` access.

Deployment Detail requires `publish` access and explicit confirmation to
revoke. It rereads Deployment Detail after the command. The live
`deployment.enabled` projection drives the displayed status and admission
form. The manifest and its digest come from the published version.

Deployment Detail reads Knowledge Access through `GET /deployments/{id}/knowledge`
in the project scope. It renders the document version ID, digest and live
access state. A publisher explicitly revokes a single version and the
panel reads the projection again. Published knowledge version views in
Catalog render version metadata. [Knowledge routes](../ControlPlane/Modules/Resources/Resources.Features/Features/Knowledge) ·
[Revocation](../ControlPlane/Modules/Governance/Governance.Features/Features/Grants/RevokeKnowledgeAccess)

When a published plan contains a `ConversationMemory` node, operators can
open a conversation with explicit consent, look up its metadata by ID and
revoke consent from the bound deployment. The form rereads metadata after
a command and retains the entered ID when the result is ambiguous.
The current deployment, active consent and expiry determine whether a
verified conversation can be sent with admission. An admission retry
retains the original `conversationId` with the rest of the request.
Deployment and role changes clear the selection. Conversation metadata
contains consent, expiry, revision and IDs. Accepted output remains in the
operator-gated Run Details view. [Consent routes](../ControlPlane/Modules/Deployment/Deployment.Features/Features/Conversations)

## Reconciliation

Operations links to the scoped lazy `/reconciliation` route. Project
`operate` access mounts two queues for the current scope. Each queue
reads its oldest 100 entries from the Control Plane and refreshes
independently. Run, ledger and tool receipt links use project `read`
access. The permitted run fragments survive sign-in and focus their
section after the asynchronous run projection renders.

Model settlement sends measured input, output and cached token counts
as exact 64-bit JSON integers with an evidence ID. The API applies the
immutable price version and attributes the result to the UTC claim month.
Tool attestation records the verified outcome and evidence against the
existing receipt. Both commands use the existing settlement endpoints.

After an ambiguous response the queue rereads its projection before
offering a deliberate retry of the same serialized payload and target.
The bounded projection can establish presence. The command's `204`
confirms the exact submission, and a conflict is displayed with the
server reason when available. Pending submissions live in the mounted
project view. [Reconciliation adapter](src/app/features/reconciliation/reconciliation-api.ts) · [Host endpoints](../ControlPlane/Modules/Deployment/Deployment.Features/Features/Reconciliation/ReconciliationEndpoints.cs)

## Hosting

Root `compose.yaml` configures the development gateway as the shared browser origin and OIDC issuer. The `console` Docker target builds the app with the npm lockfile and serves it from an unprivileged Nginx image. The gateway serves `/console/`, forwards Identity/OIDC paths including `/v1/identity` to Identity.Api, and forwards the other `/v1/` routes to ControlPlane.Host. It uses Docker DNS to re-resolve upstreams across container replacement. Control requests drop browser identity cookies. The public gateway excludes introspection. ControlPlane.Host uses the configured private backchannel.

The gateway returns `no-store` on HTML, callback documents and Control API responses. Content-hashed static files receive immutable caching. Unknown assets return `404`. The gateway sends a strict CSP for the console and loads fonts locally. The loopback stack is intended for disposable development data. For release environments configure HTTPS and the canonical issuer, exact pre-provisioned redirects, a protected introspection backchannel, production identity keys and scoped DB credentials. This FE slice requires zero SQL migrations. [Gateway](../../deploy/console/default.conf) · [Root Compose](../../compose.yaml) · [Production acceptance](../../docs/WIONAGENT.md#production-acceptance-required-before-go-live)


## Standalone development profile

The standalone Control gateway serves `/console/auth-mode.json` to enable the local-token form. The profile carries the mode only. The browser submits the operator-supplied token to the same-origin Control API for validation and keeps it in memory. Signing out clears it. The Control API resolves the actor and applies live route-scoped permissions. The combined gateway continues to serve the OIDC Console and Identity proxy on one origin. The standalone Chromium smoke exercises authoring and stops at the accepted run projection. The OIDC smoke exercises the worker receipts and final accepted output. [Control Plane development](../ControlPlane/README.md)
