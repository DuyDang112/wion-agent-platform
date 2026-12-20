# ControlPlane.Api

Vertical Slice HTTP API. See the [system manual](../../../docs/WIONAGENT.md)
for architecture, tenant permissions, [model catalog and entitlements](../../../docs/WIONAGENT.md#5-model-catalog-and-entitlements)
and [complete API routes](../../../docs/WIONAGENT.md#9-api-reference).
Register feature services and route groups in ControlPlaneRegistration.cs.
Keep command/query DTOs and handlers in the feature folder; share scoped
persistence and auth infrastructure. Runtime workers do not reference this
host. Never bypass execution stores or derive tenant authority from payload.

- Organizations/Memberships/ProjectSettings: directory and scoped administration.
- ModelCatalog: platform-authorized immutable rate cards and audit, org/project
  CAS entitlements, exact project snapshots.
- Governance: custom roles, service accounts, encrypted provider credentials
  and monthly budgets.
- Authoring/Drafts/Deployments/Runs/Approvals/Conversations/Reconciliation/
  FinOps: scoped workflow management and operation.

Swagger/OpenAPI is explicitly enabled for controlled access.
