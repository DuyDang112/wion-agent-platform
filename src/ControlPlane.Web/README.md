# WionAgent Control Plane Console

The console provides workspace selection, project operations, workflow and agent drafts, deployment inspection and run execution. The combined Compose stack authenticates with OpenIddict. The standalone Control Compose stack accepts local role tokens through the same API.

For a PostgreSQL-only Control stack and the standalone Chromium test, see [Control Plane development](../ControlPlane/README.md).

## Run with OpenIddict

Use a disposable Compose project so Identity provisions the exact browser redirects in an isolated database. The seed user is `admin` and the local default seed password is `WionAgent-Local-Demo1!`. Set `WION_IDENTITY_SEED_PASSWORD` before provisioning to choose a different password.

```powershell
docker compose -p wion-console --profile connector-demo up -d --build --wait
```

Open [the local console](http://127.0.0.1:8094/console/). The default seed username is `admin`. A fresh account may have an empty workspace directory. To populate test workspaces and exercise the console, use the smoke script below. The root gateway exposes Identity at the same canonical origin under `/identity/` and configures the web client callback at `/console/callback` and logout at `/console/welcome`.

For a retained Identity database, check the existing `wionagent-web` and Identity Console registrations against the intended issuer and callbacks before offline provisioning. The provisioning step adds the configured post-logout redirect when the web callback already matches. A different callback requires an explicit offline registration update. Follow the deployment drain procedure for retained environments.

## Build and smoke test

Use Node 22.12 or newer in the 22.x line. Run from this directory.

```powershell
npm ci
npm run build
$env:WION_CONSOLE_TEST_BROWSER = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
npm run test:smoke
```

Set `WION_IDENTITY_SEED_PASSWORD` to the password used for the disposable stack before running the smoke test. From the repository root, `bash tests/run-e2e.sh --browser` provisions this stack and runs the same browser test. When starting the test stack manually, enable the connector profile and set `WION_TASK_HTTP_ORIGINS=http://connector-demo:8080` and `WION_TASK_ALLOW_LOCAL_HTTP=true` before Compose starts. The test creates fixture organizations, projects and users, grants a mock model, and exercises imports, draft revision conflicts, publication, admission recovery, HTTP connection administration and durable run output through the browser. To use Playwright Chromium, run `npx playwright-core install chromium` and leave `WION_CONSOLE_TEST_BROWSER` unset. Optional `WION_CONSOLE_TEST_SCREENSHOTS` saves desktop and mobile screenshots to the given local directory.

## Author and run a workflow

Open a project with a permitted provider and model version. In **Workflows**, create a draft from a catalog example or import YAML. Save and pin each imported agent, select an entitled model version, save the workflow and validate the saved revision. With publish permission, publish that revision and open its deployment. With operate permission, enter schema fields and a budget and start the run. Run details shows receipts and usage. Load the accepted result after the run completes.

## Connect an MCP server

Project administrators use **MCP registry** to register an approved server,
configure a connection, review schemas, sync a read-only tool version and
grant that version. For external OAuth, create a disabled bearer connection
and register the exact `https://<console-host>/console/mcp/callback` redirect
with the provider. The operator sets the MCP and token endpoints in
`WION_MCP_ENDPOINTS` and `WION_MCP_TOKEN_ENDPOINTS`, the authorization
endpoint in `WION_MCP_AUTHORIZATION_ENDPOINTS`, and the redirect in
`WION_MCP_REDIRECT_URIS`. Set `WION_MCP_OAUTH_ROUTES` to the exact
`endpoint|tokenEndpoint|authorizationEndpoint|redirectUri` tuple. Keep the
originating project tab open while completing provider sign-in.

`bash tests/run-e2e.sh --erp` runs the protected ERP flow with real
OpenIddict client credentials and exercises the MCP Console in Chromium.
The browser OAuth fixture simulates the external authorization server and
an ambiguous completion response.

For iterative UI changes, rebuild only the gateway after editing the frontend.

```powershell
docker compose -p wion-console up -d --build --no-deps console
```

Run the Compose command from the repository root. See the [FE architecture](ARCHITECTURE.md), [working rules](AGENTS.md), and [implementation log](IMPLEMENTATION-LOG.md) for cross-session handoff.
