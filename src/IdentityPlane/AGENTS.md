# Identity Plane

- Keep Identity's PostgreSQL database and EF migration history separate from platform persistence. Use the owner connection for migrations and grants. Use the application connection for provisioning and serving.
- Preserve exact issuer, callback, audience and scope validation, S256 PKCE and live account, token and session checks. Use the same browser-client configuration for provisioning and serving.
- Keep development certificates and the Data Protection key ring on the persistent Identity key volume. Keep secrets, cookies, tokens and authorization codes out of logs.
- Keep Identity-only protocol and console checks in `src/IdentityPlane/tests`. Keep tests that call the Control Plane or ERP in the root suite. Run `bash src/IdentityPlane/tests/run.sh` for changes in this plane.
