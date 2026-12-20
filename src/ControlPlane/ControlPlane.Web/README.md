# WionAgent Control Plane Console

The console provides workspace selection, project operations, workflow and agent drafts, deployment inspection and run execution. It is authenticated by the existing OpenIddict Identity Plane.

## Run a fresh local stack

Set `WION_IDENTITY_DB_PASSWORD` and `WION_IDENTITY_SEED_PASSWORD` to disposable values in your shell. Give the seed password at least 12 characters with upper and lowercase letters, a digit and a symbol. Use a new Compose project so Identity provisions its exact browser redirects in an isolated DB.

```powershell
docker compose -p wion-console -f compose.yaml -f compose.identity.yaml -f compose.console.yaml up -d --build --wait
```

Open [the local console](http://127.0.0.1:8094/console/). The default seed username is `admin`. A fresh account may have an empty workspace directory. To populate test workspaces and exercise the console, use the smoke script below. The dev overlay exposes Identity at the same canonical origin under `/identity/` and configures the web client callback at `/console/callback` and logout at `/console/welcome`.

For a retained Identity database, check the existing `wionagent-web` and Identity Console registrations against the intended issuer and callbacks before offline provisioning. The provisioning step adds the configured post-logout redirect when the web callback already matches. A different callback requires an explicit offline registration update. Follow the deployment drain procedure for retained environments.

## Build and smoke test

Use Node 22.12 or newer in the 22.x line. Run from this directory.

```powershell
npm ci
npm run build
$env:WION_CONSOLE_TEST_BROWSER = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
npm run test:smoke
```

The smoke test uses the disposable stack and the same seed password. It creates fixture organizations, projects and users, grants a mock model, and exercises imports, draft revision conflicts, publication, admission recovery and durable run output through the browser. To use Playwright Chromium, run `npx playwright-core install chromium` and leave `WION_CONSOLE_TEST_BROWSER` unset. Optional `WION_CONSOLE_TEST_SCREENSHOTS` saves desktop and mobile screenshots to the given local directory.

## Author and run a workflow

Open a project with a permitted provider and model version. In **Workflows**, create a draft from a catalog example or import YAML. Save and pin each imported agent, select an entitled model version, save the workflow and validate the saved revision. With publish permission, publish that revision and open its deployment. With operate permission, enter schema fields and a budget and start the run. Run details shows receipts and usage. Load the accepted result after the run completes.

For iterative UI changes, rebuild only the gateway after editing the frontend.

```powershell
docker compose -p wion-console -f compose.yaml -f compose.identity.yaml -f compose.console.yaml up -d --build --no-deps console
```

Run the Compose command from the repository root. See the [FE architecture](ARCHITECTURE.md), [working rules](AGENTS.md), and [implementation log](IMPLEMENTATION-LOG.md) for cross-session handoff.
