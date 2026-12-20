# WionAgent v2.2 validation

The local release gate passed. Historical v1.9 upgrade validation remains
open because its source archive or database snapshot was removed.

| Check | Observed result |
| --- | --- |
| v2.1 baseline locked restore | Passed. The original identity package graph reported two vulnerability warnings. |
| v2.1 baseline Release solution test | 58 workflow tests passed. The Runtime project hit CS9007 in an existing Anthropic fixture. E2E was opt-in and the default run skipped it. |
| v2.1 baseline against fresh PostgreSQL 17.4 and Temporal 1.9.1 | 85 passed and one failed. The existing MCP registry test timed out creating a project through the API. |
| v2.2 locked restore and Release build | Passed with zero warnings and zero errors on the final Release build. |
| v2.2 unit tests | 59 workflow tests and 17 runtime tests passed. |
| Final Execution.E2E.Tests suite | 91 passed, 0 failed, 0 skipped against fresh PostgreSQL and Temporal. This includes 87 opt-in infrastructure cases and four transport cases with synthetic HTTP responses. |
| Combined Docker Compose stack | Built and started PostgreSQL, Temporal, five workers, the Control and Identity APIs, and both connector samples. Bootstrap exited 0. |
| Complete ERP workflow smoke | Passed. Client credentials, sibling-project credential rejection, scoped discovery and publication, duplicate admission, protected Temporal invocation, durable output, rotation, revocation and logout. |
| OpenIddict protocol smoke | Passed. S256, wrong verifier and redirect, code replay, scoped refresh, concurrent refresh, machine token scope and audience, Control Plane JWT validation and token exchange denial. |
| Alternate issuer and expiry | ERP rejected a token signed by the same development key for a different issuer. ERP also rejected a previously accepted machine token after its actual expiry. |
| Identity restart | Previously issued access and refresh tokens worked after restarting the identity container. |
| Standalone identity migration and provisioning | Migrated a separate fresh identity database. A second migration applied no changes. Provisioning produced one human subject and three OAuth application records. |
| Focused transport and refresh tests | Five passed. Includes Streamable HTTP SSE, schema drift before dispatch, timeout, connection failure and concurrent persisted refresh. |
| Offline migration from v2.1 | Applied 006 to the disposable baseline execution database. Verified the runtime grant and unchanged MCP registry digest aggregate. The source database had run and publication data but no preexisting MCP tool rows. |
| Database permissions smoke | Both provider/MCP and model catalog SQL checks passed against the combined Compose database. |
| Preserved mock demos | The standard, multi-tenant and enterprise governance HTTP demos passed against the local-auth Control Plane. |

The initial ERP run exposed an issuer discovery issue and a tool parameter
binding issue. Both were corrected before the passing ERP run. An intermediate
full regression run had 85 passes and two failures, including a five-second
HTTP harness timeout. The passing rerun used a 15-second harness timeout.

These results cover local infrastructure and mock model execution.
