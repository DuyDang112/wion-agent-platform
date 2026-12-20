# WionAgent Control Plane Web architecture

The Angular 21 console is a standalone browser application served under `/console/`. It presents scoped Control Plane data and commands for workspace selection, project operations, draft authoring, immutable publication and run execution. [Product plan](../../../docs/ANGULAR-UI-PLAN.md)

## Code boundaries

| Area | Responsibility |
| --- | --- |
| `src/app/app.routes.ts` | Lazy routes, session guard and scoped ID validation. |
| `src/app/core/auth` | OpenIddict browser session, state cleanup, safe post-login destination and token lifecycle. |
| `src/app/core/http` | In-origin API bearer interceptor and typed loading/result/failure states. |
| `src/app/core/routing` | URL ID validation and route builders for organizations/projects and API paths. |
| `src/app/core/workspace` | Typed directory/access adapter and the layout-owned current tenant context. |
| `src/app/layout` | Responsive shell, route breadcrumbs, session/account actions and status feedback. |
| `src/app/features/authoring` | Agent and workflow drafts, example/YAML sources, workflow topology, exact revision pins, compiler validation and publication. |
| `src/app/features/execution` | Deployment manifest, input and budget form, stable admission, run status, receipts, accepted output and usage ledger. |
| `src/app/features/auth`, `directory`, `project`, `platform` | Session screens, workspace selection, project overview and operations, and platform catalog. |
| `src/app/shared/ui` | Presentational brand, icon and status components. |
| `src/styles.css` | Theme, layout and reusable UI primitives. Feature CSS enters via external stylesheet imports. |

## Browser session

The console uses `wionagent-web` with Authorization Code and S256 PKCE. `oidc-client-ts` holds tokens in memory and retains temporary protocol transaction state in `sessionStorage` under `wion.console.oidc.`. A full reload requires a new authorization round-trip and can reuse the issuer session. The callback removes its query string before opening the target route. Internal return URLs go through a route allowlist. An expired or rejected token clears the session and routes to the welcome screen with the scoped destination. The interceptor scopes bearer headers to relative `/v1/` calls and ignores a late `401` if its token has already been replaced.

Sign-out obtains an antiforgery token from the Identity console interaction endpoint and posts a native form to `/connect/logout`. Identity revokes sessions for the subject and returns to the registered `/console/welcome`. The console uses `GET /v1/identity/me` to show the Identity shortcut when the existing Identity policy permits it. [Session](src/app/core/auth/console-session.ts) · [Auth page](src/app/features/auth/auth-page.ts) · [Identity provisioning](../../IdentityPlane/Identity.Api/IdentityBootstrap.cs)

## Tenant context and read contracts

`ConsoleContext` belongs to the mounted console layout. It derives `{org, project}` from the router and resolves directory metadata and permissions from `GET /v1/access`, `GET /v1/organizations/{org}/access` and `GET /v1/organizations/{org}/projects/{project}/access`. The first route projects the current human and platform admin flag. Scoped routes return the corresponding directory entry and the existing authorization policy decisions. They accept the verified actor from middleware, reusing live membership and the immutable project scope. The project access route is scoped and goes through the active-project filter.

Navigation between projects cancels in-flight reads and clears the old context. The shell revalidates every 30 seconds while visible, when the tab returns to the foreground and on explicit refresh. Successful scope reads drive feature data and permission-based navigation. A denied scope replaces its view and associated data. Independent tokens and service-account routes continue through the existing backend authorization. [Access endpoints](../ControlPlane.Api/Features/ConsoleAccess/ConsoleAccessEndpoints.cs) · [Context state](src/app/core/workspace/console-context.ts)

The current workspace list uses bounded offset pagination. The project view has scoped budget, policy and recent-run metadata. Operations uses the project operator projection. The platform model catalog is read-only at this stage. Sensitive content and accepted workflow output stay behind their existing HTTP permissions.

## Draft authoring and publication

The scoped `workflows` and `agents` routes render paged draft lists and a document editor. Workflow JSON is declarative and the topology preview shows stored node IDs and edges. YAML imports go through the compiler-facing Control Plane endpoint. An imported agent becomes a separate draft when the editor saves and pins it. The workflow records each pin as `{id, revision}` together with the provider and explicit model version choice. Existing embedded agents stay part of their saved bundle.

The editor keeps local edits in memory and uses the last loaded `expectedRevision` for save, validation, publication and archiving. A conflict leaves the working copy visible. The user can compare server content, load it, or explicitly save their edits against the newer revision. Updating a pin is a separate action. The server compiles the exact saved revision during publication and records the deployment. The UI uses separate `read`, `edit`, `publish` and `operate` projections. [Authoring API adapter](src/app/features/authoring/authoring-api.ts) · [Draft API](../ControlPlane.Api/Features/Drafts/DraftEndpoints.cs)

## Deployment and execution

Deployment pages consume the published manifest as-is, including the canonical PascalCase fields. They display exact workflow, capability, model and price pins. The admission form builds scalar fields from the pinned closed-object input schema and checks the budget. The server checks live policy and validates the complete request. A confirmed `202` opens the run identified by the confirmed scoped status URL.

Each admission creates one `runId` and keeps its input and budget in memory until the outcome is known. After an ambiguous response, the user checks that ID. A scoped `404` permits a deliberate resend of the same payload. Cancellation retains one `commandId` for that view and continues observing the durable run state. Scope or permission loss removes protected actions and associated state.

The run page polls server state and receipt projections every four seconds while visible. Automatic polling stops after 60 reads, on terminal state or on a failed read, and the user can refresh manually. The usage ledger is paged separately. The accepted artifact is fetched on explicit request for a completed run with `operate` access and is displayed only in the mounted view. [Execution API adapter](src/app/features/execution/execution-api.ts) · [Run API](../ControlPlane.Api/Features/Runs/RunEndpoints.cs)

## Hosting

`compose.console.yaml` layers a development gateway over the existing Compose files. The `console` Docker target builds the app with the npm lockfile and serves it from an unprivileged Nginx image. The gateway serves `/console/`, forwards Identity/OIDC paths including `/v1/identity` to Identity.Api, and forwards the other `/v1/` routes to ControlPlane.Api. It uses Docker DNS to re-resolve upstreams across container replacement. Control requests drop browser identity cookies. The public gateway excludes introspection. ControlPlane.Api uses the configured private backchannel.

The gateway returns `no-store` on HTML, callback documents and Control API responses. Content-hashed static files receive immutable caching. Unknown assets return `404`. The gateway sends a strict CSP for the console and loads fonts locally. The loopback overlay is intended for disposable development data. For release environments configure HTTPS and the canonical issuer, exact pre-provisioned redirects, a protected introspection backchannel, production identity keys and scoped DB credentials. This FE slice requires zero SQL migrations. [Gateway](../../../deploy/console/default.conf) · [Compose overlay](../../../compose.console.yaml) · [Production acceptance](../../../docs/WIONAGENT.md#production-acceptance-required-before-go-live)
