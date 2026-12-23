# Control Plane Web working instructions

Read the root [AGENTS.md](../../AGENTS.md), the [Angular plan](../../docs/ANGULAR-UI-PLAN.md), [FE architecture](ARCHITECTURE.md) and the latest entry in the [implementation log](IMPLEMENTATION-LOG.md) before expanding this console.

## Architecture and scope

- Build standalone Angular feature slices with lazy routes, strict templates and typed API adapters. Keep templates and presentational components separate from HTTP, session and workflow state. Add shared components when multiple features have the same behavior.
- Use Angular Signals for local view state and RxJS for cancellable reads. Derive org and project from the route. Cancel scoped work on navigation. Render loading, empty, denied and transient error states.
- Keep the combined console on the unified browser origin with OpenIddict. The standalone development gateway can advertise local-token sign-in. Validate the token through the Control API. Store user tokens in memory. Store temporary OIDC state under the existing session storage prefix. Let `/v1` resolve the authenticated actor and live grants. Attach bearer tokens only to the scoped API client. Keep protected content and credentials out of logs, browser persistence and error reporting.
- Keep styling under the strict CSP. Import component-specific CSS in the external stylesheet so Angular does not have to inject inline styles. Self-host assets. Include keyboard interaction, focus indicators, accessible labeling, responsive layouts and reduced-motion behavior.
- Treat published versions as immutable. Save, validate and publish exact draft revisions with explicit agent and model pins. Preserve the working copy on conflict and make any rebase or pin change explicit.
- Retain the same run ID and request after an ambiguous admission response. Use a scoped status check before offering an explicit resend. Reuse the cancellation command ID for the same intent. Render durable state, receipts and ledger from the API, and fetch accepted output on request under the current operator permission.
- Add Control Plane reads and commands in the owning vertical slice. Reuse existing live authorization policies and scoped queries. Keep Temporal and provider/tool I/O behind the existing server boundaries.

## Validation and handoff

Run the relevant locked restore/build and browser smoke after each implementation slice. For backend changes, run the applicable .NET unit and E2E regressions on disposable infrastructure. Validate scoped routes, role changes and the user-visible outcome of error/retry states when touched. The [README](README.md) explains the commands.

Append a dated entry to [IMPLEMENTATION-LOG.md](IMPLEMENTATION-LOG.md) after validation. Include the phase, files or contracts changed, decisions, commands and observed results, open verification and the next concrete implementation slice. Update [ARCHITECTURE.md](ARCHITECTURE.md) when a route, session rule, dependency direction, state boundary or deployment contract changes. Update this file when a decision should guide future sessions. Keep recorded evidence free of tokens, credentials and private artifact data.
