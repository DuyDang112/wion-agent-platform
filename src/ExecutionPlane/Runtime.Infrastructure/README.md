# Runtime.Infrastructure

Scoped PostgreSQL persistence, authorization, encrypted artifacts, publication, FinOps, dynamic receipts, outbox/projection and HTTP/MCP connectors. Composition via AddPostgreSqlExecutionStore, trusted tool route registration in Tool.Worker.

Agents/ owns knowledge ACL, immutable run context, consent-scoped conversation snapshots/CAS and receipt verification. Tools/Persistence owns external send permits and operator-attested reconciliation.
