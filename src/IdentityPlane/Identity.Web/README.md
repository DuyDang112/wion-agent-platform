# WionAgent Identity Console

Identity.Api serves the Angular console at `/identity/` on the same origin as the OpenID Connect issuer. The console uses its own public client, `wionagent-identity-console`, with Authorization Code and S256 PKCE. OpenIddict registers `/identity/callback` and `/identity/` as exact sign-in and sign-out redirects during provisioning.

## Run locally

From the repository root, set the disposable `WION_IDENTITY_DB_PASSWORD` and `WION_IDENTITY_SEED_PASSWORD` environment variables and run:

```sh
docker compose -p wion-identity-dev -f src/IdentityPlane/compose.identity.plane.yaml up -d --build --wait identity-api
```

Identity stores its data in `wion_identity` on the Compose PostgreSQL service
at `postgres:5432`. Open [the local console](http://127.0.0.1:8092/identity/)
and sign in with the configured seed account. The default username is `admin`. [Identity Plane configuration and tests](../README.md)

For development against a host-run Identity.Api, build the UI before starting the API. Use Node 22.12 or newer in the 22.x line.

```sh
cd src/IdentityPlane/Identity.Web
npm ci
npm run build:host
```

`npm run watch:host` rebuilds the same static directory while Identity.Api is running. The Docker identity target builds the UI from the npm lockfile. On an existing identity database, run the updated Identity.Api with `--provision` off the serving path to register the console client, then serve on the configured exact issuer origin. The feature uses the existing Identity database schema.

## Operator features

- Overview counts registered users, restricted user accounts and registered OAuth clients.
- Users supports search by username prefix or exact subject, account creation, disable and enable, and revocation of active sessions.
- OAuth clients lists configured and managed machine clients, browser clients and system registrations. Administrators can inspect bindings, register an organization/project-bound client, rotate its secret or revoke it. The console displays a new secret once.
- Security displays issuer metadata, endpoints, machine scopes and active token and authorization-code lifetimes.

Identity administrators are assigned through `WION_IDENTITY_ADMIN_SUBJECTS`. Organization and project memberships remain in the Control Plane. The Identity API checks the human subject, API scope, current user state and live token status for every admin request. The browser holds tokens in memory, and only the pending OIDC transaction uses session storage.

## Layout

- `app/core` contains typed HTTP contracts, the API adapter and the OIDC session.
- `app/features` owns each screen and its forms.
- `app/layout` owns the authenticated frame and navigation.
- `app/shared` contains reusable icons, dialog and directory controls.
- `styles` holds the console and authentication layouts.
