# Runtime.Infrastructure

Scoped PostgreSQL persistence, authorization, encrypted artifacts, publication,
FinOps, receipts, outbox delivery and projection, and HTTP/MCP connectors. Workers
compose these services through `AddPostgreSqlExecutionStore` and
`AddRegisteredConnectors`.

`Execution/Agents` owns knowledge ACL, scoped conversation snapshots and CAS,
and receipt verification. `Execution` also implements Core's scoped preparation
and completion boundaries. `ToolCalls` owns tool send permits, connector
authorization, and operator-attested reconciliation.
