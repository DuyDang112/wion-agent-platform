# Identity Plane architecture

Identity owns sign-in, browser sessions, OpenIddict grants and tokens, user administration and machine-client registration. The Angular console calls the Identity administration API on the issuer's origin. Control Plane consumes verified Identity tokens and owns organization and project membership. ERP and other registered resources use introspection to check token state and authenticate the intended audience.

```mermaid
flowchart LR
    Browser[Browser and Identity Console] --> Identity[Identity.Api]
    Control[Control Plane API] -->|Discovery and introspection| Identity
    Resource[Registered resource] -->|Introspection| Identity
    Identity -->|Application role| DB[(wion_identity)]
    Migration[Identity migration job] -->|Database owner| DB
    Provision[Identity provisioning job] -->|Application role| DB
    Identity --> Keys[Signing and session keys]
```

## Startup and data ownership

1. The local PostgreSQL job creates `wion_identity` and its roles.
2. `Identity.Api --migrate` uses the Identity database owner connection and applies the Identity EF migration history. It needs the database connection for this work.
3. The grants job gives the application role access to Identity tables and sequences. The owner retains schema and migration history access.
4. `Identity.Api --provision` uses the application role to seed the administrator and register the browser, configured machine and introspection clients. The same issuer and browser settings are passed to provisioning and serving.
5. The serving API uses the application role and starts serving after the deployment jobs succeed. Compose checks local OIDC discovery. The container serves the Identity Console from its static build, with same-origin discovery and the exact registered console callback.

The two Identity database roles are local to this deployment setup. Identity keeps its database and EF history separate from platform migrations. For a managed deployment, provision the owner and DML role in the deployment environment, run the migration and provisioning jobs separately, and serve with the DML connection. Configure persistent certificates and Data Protection storage for the serving deployment. [Managed deployment settings](../../docs/V2.2.md#deployment-and-examples)

## Protocol boundaries

Browser sign-in uses Authorization Code with S256 PKCE and exact redirect URIs. Administration requires a human access token, the Identity API scope, an allowlisted subject and current account and token state. Machine registrations bind the client to its resource, scope and org/project identifiers. The consuming resource validates these claims against its own authorization policy.

The standalone suite lives in [IdentityPlane/tests](tests/run.sh). The root smoke suite checks the token boundary at Control Plane and exercises the protected ERP workflow. [Root test guide](../../tests/README.md)
