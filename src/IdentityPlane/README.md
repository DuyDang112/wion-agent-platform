# Identity Plane

Identity.Api hosts the OpenIddict issuer, the Identity administration API and the Angular Identity Console. It runs with PostgreSQL and serves the console at `/identity/`.

## Run independently

From the repository root, use a development Compose project and set credentials for the Identity database owner and first administrator.

```bash
export WION_IDENTITY_DB_PASSWORD="$(openssl rand -hex 24)"
export WION_IDENTITY_SEED_PASSWORD="Aa1!$(openssl rand -hex 24)"
docker compose -p wion-identity-dev -f src/IdentityPlane/compose.identity.plane.yaml \
  up -d --build --wait --wait-timeout 120 identity-api
```

To start PostgreSQL first, run `docker compose -p wion-identity-dev -f compose.infrastructure.yaml up -d --wait postgres`. The Identity command uses the same project and PostgreSQL volume. It creates the Identity database and roles, migrates the schema, grants application access, provisions the administrator and clients, then waits for OIDC discovery to become ready.

Open [Identity Console](http://127.0.0.1:8092/identity/) and sign in with the seed account. The default username is `admin`.

| Setting | Development use |
| --- | --- |
| `WION_IDENTITY_PORT` | Loopback port for the issuer and its console. Default `8092`. |
| `WION_IDENTITY_REDIRECT_URI` | Exact callback for the separate `wionagent-web` client. Default `http://127.0.0.1:8091/callback`. The Identity Console callback is derived from its issuer at `/identity/callback`. |
| `WION_IDENTITY_DB_PASSWORD` | Password for the `wion_identity` database owner used by the database jobs. |
| `WION_IDENTITY_RUNTIME_DB_PASSWORD` | Password for the restricted `wion_identity_runtime` role used by provisioning and API requests. Compose supplies a disposable loopback-development default. |
| `WION_IDENTITY_SEED_SUBJECT`, `WION_IDENTITY_SEED_USERNAME`, `WION_IDENTITY_SEED_PASSWORD` | Initial operator identity. The password needs at least 12 characters. Re-running provisioning preserves existing credentials. |
| `WION_IDENTITY_ADMIN_SUBJECTS` | Semicolon-delimited subject allowlist for Identity administration. Defaults to the seed subject. |

Keep the issuer port and registered callbacks consistent with an existing project's database. The `identity-keys` volume stores local OpenIddict development certificates and the ASP.NET Core Data Protection key ring.

## Build, test and stop

```bash
dotnet restore src/IdentityPlane/Identity.Api --locked-mode
dotnet build src/IdentityPlane/Identity.Api -c Release --no-restore
bash src/IdentityPlane/tests/run.sh
docker compose -p wion-identity-dev -f src/IdentityPlane/compose.identity.plane.yaml stop identity-api
```

The locked Docker build includes the Angular console. The test runner uses its own project, PostgreSQL data, key ring, credentials and loopback port. It checks the Identity API and console, restarts PostgreSQL, recreates the API container and removes its test resources. Set `WION_TEST_IDENTITY_PORT` to choose the test issuer port.

Use `down` on the same Compose project to stop PostgreSQL as well. The default `down` retains the data and key volumes. [Identity Console development](Identity.Web/README.md) · [ERP and Control integration](../../docs/V2.2.md#deployment-and-examples)
