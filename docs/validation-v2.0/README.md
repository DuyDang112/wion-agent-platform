# Version 2.0 validation evidence

Tested from the supplied **WionAgent_Platform_v1.9.zip** source
(SHA-256 a6d42d7e6258eb864effddb32cae3471dbde3dae3e4201bb1b7981066383fc60).
No production-hardening feature expansion or dependency upgrade was performed.

## Environment

- .NET SDK 10.0.100, locked packages, Linux.
- Native PostgreSQL 17.12, isolated new disposable database.
- Temporal CLI 1.9.1 (server 1.32.0) native dev server, separate SQLite file.
- Five real .NET worker processes, separate API and synthetic HTTP/MCP connector.
- Actual transaction, RLS and Temporal history behavior; deterministic mock LLM.

## Results

| Check | Result | Evidence |
|---|---|---|
| Locked restore | PASS | restore.log |
| Debug solution build | PASS, zero warnings/errors | build.log |
| Workflow unit (compiler/schema/serialization) | 58/58 | workflow-unit.log |
| Runtime unit (crypto, price model, backpressure) | 10/10 | runtime-unit.log |
| Full execution E2E | 84/84, no failures/skips | e2e-full.log |
| Total distinct automated test cases | 152/152 | above |
| Release publish | 8/8 executable hosts | release-publish.log |
| Populated v1.9 → v2.0 migration | PASS | upgrade.log |
| Catalog SQL role privileges/RLS + immutable columns | PASS | upgrade.log |
| Three HTTP demos after migration; Swagger + five readiness probes | PASS | upgrade.log |
| Changed C# whitespace verification | PASS | syntax-check.txt |
| Compose/deployment/definition YAML, Python, shell and relative documentation links | PASS (syntax/static) | syntax-check.txt |

Full E2E includes all 77 v1.9 cases (two custom model tests updated to the new
platform+grant API) plus 7 hierarchical model governance cases. The formatted
test source changes after E2E are whitespace only. Release publish compiles the
actual final host code. No duplicated targeted test counts are included.

The populated native upgrade creates v1.9 built-in and custom versions, a
disabled custom grant, settled usage and a pending model receipt; applies only
004-model-catalog.sql; verifies old deployment/price pins, unchanged disabled
grant revision, monthly and run holds, exact replay and once-only reconciliation.
Also checks PostgreSQL role permissions and tenant RLS using
tests/smoke/model-catalog-permissions.sql. The deliberately rejected insecure
production startup prints an "Aborted" line: that is the expected negative test,
not a migration failure. All three demo scripts and probes pass afterwards.

Local mock usage is synthetic: no real provider charge. No Docker daemon or
Kubernetes cluster was available; Compose/K8s YAML was syntax-checked, not
launched. No actual external provider, authenticated TLS/OIDC integration,
production load/soak or HA/DR validation. The operational readiness gates
in the system manual remain required before production.
