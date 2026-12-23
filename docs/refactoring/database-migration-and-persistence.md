# WionAgent — Database Migration & Shared Persistence Refactor

> Current rollout decision: Database.Migrations is the platform authority for fresh installs, managed databases and verified adoption. The historical SQL remains in Git revision `1bfbe71`. The deployed source tree and the fixtures use Persistence only.

**Document type:** Implementation specification for Codex  
**Target milestone:** v2.3 foundation, before creating new declarative task tables  
**Status:** Proposed architecture; implementation and runtime verification are still required  
**Primary stack:** .NET, EF Core, Npgsql, PostgreSQL, Temporal, OpenIddict  
**Language:** English for repository-ready implementation instructions

---

## 0. Goal, baseline and scope

Replace handwritten, manually synchronized PostgreSQL schema installation scripts with one versioned migration authority for the WionAgent Control and Execution domains. Preserve raw SQL for concurrency-sensitive execution commands. Make both planes independently deployable and testable without duplicating their database models or compromising transactional consistency.

### 0.1 Baseline selection

- Use the actual validated v2.2 Git checkout when available. Read root and nested AGENTS.md, README.md, architecture.MD, system manual, release validation, and migration notes.
- The source examined for this specification was the **v2.1 Preview**. Its source-only status must not be mistaken for a passing build. Historical v2.0 test evidence is not proof of v2.1 or v2.2 validity.
- Verify actual paths, dependency versions, schema and migration stage in the selected checkout. Do not regenerate the platform based solely on file names in this document.
- If only an unverified preview is available, establish the v2.2 baseline separately or report the blocker. Do not introduce missing identity/MCP features under this migration refactor.
- This specification precedes the companion Execution Workers & Declarative Tasks refactor. Do not simultaneously change queue topology, orchestration, task semantics or model/provider behavior.

### 0.2 Required outcomes

1. Shared canonical relational mappings for Control and Execution data, organized by ownership.
2. A dedicated migration project with one EF Core ModelSnapshot and migration history for the platform database.
3. Explicit, reviewed PostgreSQL migration SQL for objects EF does not fully model.
4. A safe fresh install path and controlled adoption path for an already initialized database.
5. No schema/data drift from the validated baseline, unless separately approved and versioned.
6. One deployment-only migrator; no automatic DDL in API/worker startup.
7. Shared scope-aware connection and transaction infrastructure.
8. Preserve raw SQL atomic commands, exact lock ordering, worker authorization, immutable publication, duplicate detection, outbox and ledger semantics.
9. The same migration artifact provisions local demo, Execution-only tests, Platform tests, staging and production.
10. Tests and evidence for schema equivalence, populated upgrade, security permissions, concurrency, operational safety and E2E compatibility.

### 0.3 Explicit non-goals

- Physical separation of the Control and Execution databases.
- Replacing all Npgsql commands with EF Core writes, repositories or UnitOfWork per entity.
- Renaming existing tables/columns, changing money precision, converting canonical JSON text to jsonb, changing identity algorithms, rebuilding data, or normalizing all historical tables.
- New business tables for tasks, additional workflow engine, splitting services, sharding, partitioning or distributed transactions.
- Replacing OpenIddict or managing Temporal server storage schema with platform migrations.
- Forcing an in-flight production migration or claiming rolling migration, HA/DR or production readiness without evidence.

## 1. Current-state assessment

The inspected preview has the following important sources. Review the actual baseline before implementation.

| Existing artifact | Responsibility / action |
|---|---|
| deploy/postgres/001-execution-foundation.sql | Runs, artifacts, model calls, project scope, budgets, immutable deployment/published versions, worker leases, outbox, RLS, initial role grants |
| deploy/postgres/002-workflow-runtime.sql | Dynamic graph steps, definition keys, approval, tool receipts, knowledge/conversation state, reconciliation |
| deploy/postgres/003-control-governance.sql | Organization/project directory, members, drafts/audit, settings, worker topology, service accounts, monthly budgets, functions and triggers |
| deploy/postgres/004-model-catalog.sql | Platform model/price catalog, org/project grants, migration/backfill, immutability and audit |
| deploy/postgres/005-provider-connections.sql | Org provider credentials, adapter flags, MCP registry/connection/permission and OAuth state |
| src/ControlPlane/ControlPlane.Api/Infrastructure/Persistence/ControlReadContext.cs | Partial keyless read models mapped to existing tables; explicit scoped no-tracking queries |
| src/ControlPlane/ControlPlane.Api/Infrastructure/Persistence/ControlDatabase.cs | Scoped non-owner connection checkout; EF reads and raw SQL commands/audit |
| src/ExecutionPlane/Runtime.Infrastructure/Persistence/Db.cs | Npgsql scoped connection + parameterized command helpers |
| Runtime.Infrastructure/DependencyInjection.cs | Data source lifecycle, scope binding, runtime stores, worker roles |
| ControlPlane.Bootstrap | Explicit provisioning; distinguish schema migration from data/tenant/bootstrap duties |
| src/IdentityPlane/Identity.Api/IdentityDatabase.cs | Separate OpenIddict/Identity database |
| Identity.Api/IdentityBootstrap.cs | Preview development-only EnsureCreated; check validated v2.2 migration design separately |
| compose.yaml | Previously mounts deploy/postgres into docker-entrypoint-initdb.d; health check assumes schema created before bootstrap |
| tests/WionAgent.Execution.E2E.Tests/Infrastructure/ExecutionFixture.cs | Previously discovers and executes ordered SQL files on a disposable empty schema |
| tests/smoke/upgrade-*.sh, deploy/postgres/README.md | Historical upgrade evidence and compatibility requirements |
| Directory.Packages.props, global.json, packages.lock.json | Central package versions, SDK and locked restore |

Important: old scripts are a **historical sequence**, not a canonical definition of final schema. They alter constraints, rename tables, narrow grants, backfill data and replace functions. Do not map the intermediate shapes. Construct the baseline from the final schema obtained by applying the exact prior release sequence in a disposable database.

The preview uses PostgreSQL-specific RLS policies, forced RLS, partial indexes, check constraints, column-level grants, SECURITY DEFINER functions, immutable triggers and a monthly budget trigger. These are correctness/security behavior, not optional optimization.

## 2. Architecture and decisions

### ADR-DB01 — One platform database, logical ownership

Keep the existing PostgreSQL database and control/execution schemas. The identity database and Temporal service storage remain separate, owned by their respective systems.

```mermaid
flowchart TB
    CP[ControlPlane.Api - vertical slices] --> CR[Control read context and commands]
    EP[Execution workers and dispatcher] --> ER[Execution read context and atomic stores]
    CR --> SP[Persistence.PostgreSql - mappings / scoped connections]
    ER --> SP
    SP --> DB[(Platform PostgreSQL)]
    subgraph Ownership[Logical domains in platform database]
        C[control schema: directory, drafts, membership, audit]
        E[execution schema: publication, runs, governance and accounting]
    end
    DB --- Ownership
    M[Database.Migrations - deployment-only] --> DB
    I[Identity.Api] --> IDB[(Separate identity database)]
    EP --> T[Temporal]
```

The location of a table is not identical to its business ownership. Some governance data physically exists in execution schema because runtime requires live authorization and transactional consistency. Preserve its authoritative owner and allowed writer.

Separate database roles and scopes remain mandatory. Sharing a mapping assembly must never give a runtime role schema-owner privileges.

### ADR-DB02 — Hybrid EF Core + Npgsql

- EF Core owns canonical mappings, relational schema evolution and read queries where suitable.
- Existing atomic raw SQL remains for exact locks, CAS, idempotency, ledger reserve/settle, send permits, outbox, leases, receipt confirmation, artifact encryption and finalization.
- PostgreSQL-specific DDL is part of versioned migration, not a second deployment pipeline.
- EF read contexts must not be used to mutate execution records outside approved command services.
- Do not introduce a generic repository abstraction or generic CRUD service over run/receipt/financial state.

### ADR-DB03 — Centralized migration authority, independently deployed planes

One source-controlled migration chain for platform DB. A one-shot migration job applies a reviewed artifact. Control and Execution hosts consume a compatible schema and never run migrations. Shared DB does not mean ControlPlane.Api must be running for Execution Plane to operate.

### ADR-DB04 — Immutable history and additive evolution

No changes to canonical published bytes, existing digest contracts, stable runtime IDs or historical ledger. Use expand/contract for future schema evolution where online deployment is required. This baseline adoption may use an explicit coordinated maintenance window; do not promise active-history compatibility until proven.

### ADR-DB05 — Role provisioning is separate from schema migration

PostgreSQL roles are cluster-scoped and may be managed by operator/IaC. The old local scripts create roles with development passwords. **Do not embed those passwords or CREATE ROLE LOGIN PASSWORD defaults in production migrations.** Use environment/secret-managed credential provisioning, exact ownership and grants. Role provisioning is out-of-band deployment preparation, not a second source of table/schema DDL.

## 3. Target package structure

```text
src/
  BuildingBlocks/
  Persistence/
    Persistence.PostgreSql/
      Entities/
        Control/
        Execution/
        Governance/
        FinOps/
        Integrations/
      Configurations/
        Control/
        Execution/
        Governance/
        FinOps/
        Integrations/
      DbContexts/
        ControlReadDbContext.cs
        ExecutionReadDbContext.cs
      Tenancy/
        ScopedConnectionFactory.cs
        ScopeBinding.cs
      Transactions/
        PostgresTransactionRunner.cs
      DependencyInjection.cs
      WionAgent.Persistence.PostgreSql.csproj
    Database.Migrations/
      PlatformDbContext.cs
      PlatformDesignTimeDbContextFactory.cs
      MigrationRunner.cs
      SchemaContractVerifier.cs
      BaselineAdoption/
      Migrations/
        InitialPlatformBaseline.cs
        PlatformDbContextModelSnapshot.cs
      Sql/
        Baseline/
          Policies/
          Functions/
          Triggers/
          Grants/
      Program.cs
      WionAgent.Database.Migrations.csproj
  ControlPlane/
  ExecutionPlane/
    Runtime.Abstractions/
    Runtime.Infrastructure/
    Runtime.MAF/
    Runtime.Temporal/
    Workers/
  IdentityPlane/
  Workflow/
  SDK/
deploy/
  postgres/
    README.md
    legacy/                     # historical immutable scripts, no normal install mount
    provisioning/               # role/database provisioning; no table migrations
  ...
tests/
  WionAgent.Persistence.IntegrationTests/
    Schema/
    Migration/
    Tenancy/
    Transactions/
    FinOps/
  WionAgent.Execution.E2E.Tests/
  WionAgent.Workflow.UnitTests/
  WionAgent.Runtime.UnitTests/
```

Package names are target names; follow actual repository conventions where necessary. Do not create empty packages or move unrelated business logic.

### 3.1 Dependency direction

| Project | May depend on |
|---|---|
| Persistence.PostgreSql | Common scope/result primitives and EF/Npgsql; never worker or API hosts, Temporal, MAF |
| Database.Migrations | Persistence.PostgreSql, provider + EF design/CLI dependencies |
| ControlPlane.Api | Persistence.PostgreSql, application services and existing shared execution contracts/store where needed |
| Runtime.Infrastructure | Persistence.PostgreSql, Runtime.Abstractions, existing workflow/compiler contracts |
| Runtime.Abstractions / Workflow.Definitions | No EF, Npgsql or migration dependency |
| IdentityPlane | Its own identity persistence/migration authority |
| Worker hosts | Runtime.Infrastructure / adapters; no Database.Migrations reference at runtime |

If moving `Db.cs` or connection infrastructure creates a dependency cycle, extract the common primitive rather than make Persistence depend on Runtime.Infrastructure. Preserve service responsibility and DI lifetime. Do not move execution state-machine logic, budget algorithms or security policy into entity configurations.

### 3.2 Class responsibility and lifetime

- Entity: database representation, not an executable domain aggregate.
- Configuration: exact shape/constraints/defaults/indexes for one table, small and reviewable.
- Context: maps its permitted entity subset, read-only runtime behavior where applicable.
- Factory: owns connection checkout + scope initialization, not user authorization.
- Transaction runner: opens transaction, passes exact connection/transaction, commits only valid result.
- Store/handler: domain-specific SQL/flow, policy, state transition and result.
- Migration runner: verify/preflight/apply/adopt, separate process with elevated short-lived credentials.

Use one pooled NpgsqlDataSource per process and compatible role/connection configuration. No pool per project. Fresh context/scope per operation; never singleton DbContext. Bounded query pagination, no tracking for read handlers, cancellation propagation.

## 4. Canonical database model and mappings

### 4.1 Full migration model, smaller runtime models

`PlatformDbContext` is migration-specific and includes every platform-owned relational table, with real primary keys and exact mappings. It is not injected into API/worker business services.

`ControlReadDbContext` and optionally `ExecutionReadDbContext` expose only relevant read projections/subsets. Reuse canonical table/column configurations where sensible. Keep projected keyless read models when they prevent reading sensitive or ungranted columns; don't force full entity materialization of encrypted secret rows just to remove DTOs.

No migration generation from read contexts. If a read context includes keyless projections or maps a read-only table as view, it remains a query mapping only and must not appear as a migration owner. Never accidentally use ConfigureConventions/ApplyConfigurationsFromAssembly in a read context so broad that it imports all platform entities or creates cross-domain navigations.

Use explicit configuration lists or controlled registration groups, reviewed in tests. The migration context applies all owned relational configurations and no accidental read-only DTOs.

### 4.2 Mapping example (based on actual preview names)

Illustrative snippet, not a complete entity. Fill every actual column and constraint from catalog inventory. Existing SQL uses org, project, run_id, budget_limit, etc.; no automatic column rename.

```csharp
internal sealed class RunConfiguration : IEntityTypeConfiguration<RunEntity>
{
    public void Configure(EntityTypeBuilder<RunEntity> builder)
    {
        builder.ToTable("runs", "execution");
        builder.HasKey(x => new
        {
            x.OrganizationId,
            x.ProjectId,
            x.RunId
        });
        builder.Property(x => x.OrganizationId).HasColumnName("org");
        builder.Property(x => x.ProjectId).HasColumnName("project");
        builder.Property(x => x.RunId).HasColumnName("run_id");
        builder.Property(x => x.DeploymentId).HasColumnName("deployment_id");
        builder.Property(x => x.BudgetLimit)
            .HasColumnName("budget_limit").HasPrecision(20, 8);
        builder.Property(x => x.ReservedUsd)
            .HasColumnName("reserved_usd").HasPrecision(20, 8)
            .HasDefaultValue(0m);
        builder.Property(x => x.SpentUsd)
            .HasColumnName("spent_usd").HasPrecision(20, 8)
            .HasDefaultValue(0m);
        builder.Property(x => x.Revision)
            .HasColumnName("revision").HasDefaultValue(0L)
            .IsConcurrencyToken();
        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at").HasColumnType("timestamptz")
            .HasDefaultValueSql("clock_timestamp()");
        // Map every remaining property, nullability, keys, check constraints,
        // index names/filters, foreign keys and delete behavior exactly.
    }
}
```

Use EF property concurrency token only as appropriate; raw SQL commands must keep existing WHERE revision/fence/identity checks. A mapping flag alone cannot replace those SQL invariants.

### 4.3 Non-negotiable mapping rules

- Composite tenant keys and tenant-scoped foreign keys use exact existing definitions. Do not invent extra FKs, cascades, or rename constraint names during baseline adoption.
- Preserve numeric(20,8) precision/scale, signed ledger deltas, decimal/UTC accounting, defaults, SQLSTATE error contracts, timestamp semantics, text enums, check constraints and nullability.
- Preserve canonical_json, start_json, result_json, quote_json etc. as the baseline column types. Canonical JSON is content-addressed text; never normalize whitespace, reorder properties or convert to jsonb as part of baseline consolidation.
- Preserve bytea encrypted data, key IDs, digests, artifact size and AAD-related identity fields. Never decrypt/re-encode credentials or artifacts during schema adoption.
- Preserve generated/default key behavior: no new surrogate sequences for identities derived from content or stable invocation; no EF automatic GUID regeneration of immutable IDs.
- Match exact FK delete actions (typically restrict/no action), partial indexes and sort order, uniqueness, lengths/byte bounds and default expressions; do not accept generated cascade-delete behavior without review.
- Map all actual baseline tables, including disabled legacy credential tables retained for rollback/data retention; no accidental drops from incomplete model.
- Full migration context schema test compares its relational model to final database. No unintentional unowned platform tables. Document intentional raw SQL-only objects.
- SQL command names/columns must be parameterized and explicit; do not interpolate tenant input, raw identifiers, or credential values.

## 5. Data consistency, ownership and transactions

### 5.1 Ownership matrix

| Data | Authoritative writer | Access rule |
|---|---|---|
| Organizations, project directory, membership/roles | Control governance | Live scoped authorization |
| Execution project admission state/settings | Shared governance services | Atomically provision with directory; no independent shadow copy |
| Draft definitions | Control authoring | CAS revision + audit |
| Published versions, deployments, definition keys | Shared publication service | Immutable; version/hash exact |
| Model catalog and entitlement | Platform/org/project governance | Live grants; immutable model/price versions |
| Provider credentials, MCP connections, tool grants | Authorized project/org admin command services | Separate vault and scope |
| Run admission and durable command outbox | Shared execution admission service | One transaction; stable fingerprint |
| Activity leases, step execution, receipts | Execution stores | Exact scope and fence |
| Cost limits | Control governance | CAS, prevent conflicting lower caps |
| Reservations, spent, usage ledger | Execution FinOps stores | Atomic hierarchical cap enforcement; append-only ledger |
| Approval decisions | Authorized approval command service | Durable command + notification; first valid decision |
| Conversation state | Existing governed finalization | Consent, pinned scope and CAS |

Control Plane reads runtime status and calls public/shared command contracts for admission/cancellation/reconciliation, not arbitrary UPDATE against run/receipt table. Physical schema is not permission to modify other owners.

Where directory and execution-project rows must both exist, insert/update within the same governed transaction. Preserve existing seed_project_settings trigger and org/project provisioning behavior; don't create competing app-side settings initialization. Avoid duplicate current permissions or periodic copies.

### 5.2 Transaction boundaries

```mermaid
sequenceDiagram
    participant C as Control Plane or trusted harness
    participant S as Admission service
    participant D as PostgreSQL
    participant O as Durable dispatcher
    participant T as Temporal
    C->>S: Admit exact scoped run
    S->>D: BEGIN
    S->>D: Check live policy and immutable pin
    S->>D: Insert admitted run + input + outbox
    S->>D: COMMIT
    S-->>C: Run ID
    O->>D: Claim durable command, commit
    O->>T: Start mapped workflow outside SQL transaction
    O->>D: Fenced ACK or retry
```

Retain existing lock ordering from AGENTS.md and code. Project policy/shared advisory lock before run locks where applicable, org then project budget account ordering; model-version governance locking retained. Do not unconditionally wrap all commands in retryable generic transaction helpers. Re-execute only a proven safe idempotent transaction before external dispatch; no generic retry that replays committed external send.

### 5.3 Shared connection + transaction contracts

Target contracts; adapt to existing BuildingBlocks result types and avoid duplicate scope abstractions.

```csharp
public interface IScopedPostgresConnectionFactory
{
    ValueTask<NpgsqlConnection> OpenAsync(
        ProjectScope scope, CancellationToken cancellationToken);
}

public interface IPostgresTransactionRunner
{
    Task<Result<T>> RunAsync<T>(
        ProjectScope scope,
        Func<NpgsqlConnection, NpgsqlTransaction,
            CancellationToken, Task<Result<T>>> operation,
        CancellationToken cancellationToken);
}
```

Expected behavior:
1. Factory is injected with existing non-owner NpgsqlDataSource and trusted scope binding. Actual authentication/authorization remains in API/worker boundary, not merely a method argument.
2. Open pooled connection, bind exact verified organization/project (and org-only directory scope where established).
3. Begin transaction. Callback uses same connection and transaction for every command. No external HTTP, MCP, LLM or Temporal RPC while transaction open.
4. Commit only successful result; failed result, exception or caller cancellation rolls back/disposes. Commit acknowledgement may be lost; existing idempotency logic handles ambiguity. Do not retry externally committed claims.
5. Dispose readers, transactions, connections and DbContext correctly; no connection/transaction escaping scope.

If EF query participates in a raw SQL transaction, construct provider context on the **same already-scoped NpgsqlConnection** and enlist with Database.UseTransactionAsync(transaction). The caller owns the connection/transaction; context disposal must not close them. No independent SaveChanges transaction or differing role. Keep EF read-only where appropriate and materialize results before disposal. Use explicit bounded queries, not shared IQueryable across scopes.

### 5.4 Immutable snapshot + live governance

Migration is not authorization. Keep existing verified pinned immutable manifest/version cache bounded by project, version and digest. Never cache live permissions or revocation without a separate reviewed consistency protocol. Every fresh dispatch requires current grant, credential, project/deployment enabled and budget check; accepted receipts are never resent. Revoke state is authoritative in database.

### 5.5 Tenant-scoped connection safety

Existing runtime `Db.OpenAsync` sets session settings wion.org/wion.project per checkout; ControlConnectionPool also scopes every checkout. Consolidate exact semantics, not just a convenience wrapper.

- Preserve the validated session binding/reset model as first step. Prefer transaction-local scope only in separately tested transactions that keep all operations inside the bound transaction; do not change current nontransactional read behavior blindly.
- Disable NoResetOnClose and Multiplexing per existing safety constraints. Verify pool reset plus binding on every checkout; alternating tenants on a pool of size 1, exceptions/cancellation and concurrent operations.
- No scoped context reused across tenants; no ambient mutable global scope. Bind exactly once from trusted route/worker metadata.
- EF query filters are defense-in-depth, not sole security boundary. Retain explicit scope predicates, composite keys/FKs and DB RLS.
- RLS via session settings protects against query mistakes, not a fully compromised trusted DB principal that can choose scope; maintain exact least privileges and workload credentials.
- Org-only directory and SECURITY DEFINER access remain special reviewed scoped paths; do not grant cross-tenant visibility through a generic query.
- Runtime/control users are not owners, superusers, BYPASSRLS or migration users. Do not give them DDL rights to satisfy startup.

## 6. Migration design

### 6.1 One migration chain for platform database

Use the existing EF Core/Npgsql provider version aligned with Directory.Packages.props/global.json. Add EF design package and repo-local dotnet-ef tool manifest if needed; pin compatible versions and generate/review lockfiles. Avoid unrelated dependency upgrades.

Create PlatformDbContext + IDesignTimeDbContextFactory. The design-time factory must not start Control/Identity/Temporal hosts or require production secrets. A clearly isolated placeholder local connection configuration is sufficient for scaffolding; real migration connection is injected only into migrator at deployment. Keep migrations assembly explicit and avoid circular references.

Choose and document one history table, e.g. provider default public."__EFMigrationsHistory" (lock down schema/table privileges) or explicitly configured metadata schema pre-provisioned before history access. **One authoritative history** for platform DB, no duplicate table per plane. Identity uses its own history on its separate DB. If baseline already has migrations, preserve actual history and adopt only missing models; never erase/reinitialize existing EF history.

Commit:
- InitialPlatformBaseline + its designer metadata and ModelSnapshot.
- Reviewed PostgreSQL-specific SQL fragments or embedded constants/resources.
- Subsequent forward migrations for changes, never edit prior applied migration.
- Version/compatibility documentation (minimum and maximum compatible schema for each host release).
- Generated SQL/bundle in release artifact; avoid hand-maintaining generated SQL as a second authoritative source.

If SQL embedded resources are used, version them with the migration and ensure runtime bundle has every byte embedded. Do not read an arbitrary mutable file from deployment directory at migration execution. Historical SQL must remain immutable/reproducible. Name objects explicitly, preserve create/drop dependency ordering.

### 6.2 PostgreSQL-specific inventory and migration ownership

EF model snapshots cannot fully detect the following objects. Capture and preserve them as reviewed migration SQL plus schema/behavior tests.

| Object | Requirements |
|---|---|
| ENABLE and FORCE ROW LEVEL SECURITY | Exact per-table state; policy USING and WITH CHECK, target roles/commands |
| Roles / grants | Existing effective table, column, schema, function grants and revocations; roles provisioned externally |
| Immutability triggers | published_versions, deployments, definition_keys, usage_ledger, immutable audit/reconciliation and any later baseline objects |
| execution.apply_monthly_usage trigger/function | UTC month from original claim, reserve caps, org-before-project loop, SQLSTATE W1901; AFTER INSERT behavior avoids duplicate accounting on conflict/no insert |
| seed_project_settings | Exactly one settings row on project provisioning |
| Worker discovery / assignment functions | Project scope, pool/template/shard bounds, security definer checks and existing function signatures |
| control.list_organizations / monthly_project_costs / has_custom_membership | Verified subject and scoped bounded queries |
| Partial indexes / constraints | Preserve exact names, predicates, expressions and type/precision |
| Catalog seeds / topology metadata | Stable built-in model/price/version IDs and canonical hashes; required reference rows exactly once |

Security-definer functions require reviewed owner role, fixed trusted search_path, fully qualified objects, controlled EXECUTE grants and explicit PUBLIC revoke. Preserve baseline semantics and privilege boundaries. Do not automatically change owner to an arbitrary high-privilege runtime user; reconcile function owner/BYPASSRLS needs with security review and tests. Explicit extension requirements and version documented.

Example migration fragment (illustrative; for actual owned task table only in later feature migration, not baseline):

```csharp
protected override void Up(MigrationBuilder migrationBuilder)
{
    // Generated relational operations omitted.
    migrationBuilder.Sql("""
        ALTER TABLE execution.task_permissions ENABLE ROW LEVEL SECURITY;
        ALTER TABLE execution.task_permissions FORCE ROW LEVEL SECURITY;
        CREATE POLICY tenant_scope ON execution.task_permissions
          USING (org::text = current_setting('wion.org', true)
                 AND project::text = current_setting('wion.project', true))
          WITH CHECK (org::text = current_setting('wion.org', true)
                      AND project::text = current_setting('wion.project', true));
        """);
    // Explicit least-privilege role grants and their matching tests.
}
```

Do not paste entire legacy scripts (including their BEGIN/COMMIT, intermediate DROPs, data migrations and password-bearing CREATE ROLE) into one migration. Produce final table definitions via EF model + explicit final PostgreSQL objects. Separate cluster/database provisioning from relational schema migration. For nontransactional DDL (e.g. concurrent indexes) use deliberately planned migration operations and failure/recovery strategy; do not mix into an atomic baseline accidentally.

### 6.3 Clean install vs data provisioning

Schema migration creates schema, constraints, functions, policies, grants and required immutable platform reference rows. Business/demo data provision is a separate explicit bootstrap.

- Keep schema reference data required for correctness (built-in catalog version, topology) at exact stable identity and bytes; preserve actual baseline seed values.
- Do not use migration to seed local admin passwords, provider secrets, user tokens, tenant credentials or synthetic artifacts on a production database.
- Operators create required DB roles/secrets before migrator; local-only role provisioning explicitly gated and never copied to prod.
- Bootstrap provisions organizations/projects/demo defaults and worker tokens only as configured, idempotent with audit.
- Existing populated databases must not rerun reference backfills or bootstrap and reset disabled grants, revisions, budget holds or keys.
- Identity database uses existing validated independent migration/identity bootstrap flow; do not include OpenIddict tables in PlatformDbContext. If Identity still uses EnsureCreated in preview, resolve it in v2.2 scope; do not expand this work.

## 7. Baseline adoption strategy (highest-risk phase)

### 7.1 Inventory actual baseline

Create a completely disposable database from the exact selected release's historical installation/upgrade instructions. Record:
- Git SHA or archive hash, PostgreSQL/provider/.NET versions, database encoding and relevant settings.
- Final `pg_dump --schema-only` (including ACLs/owners; normalize only irrelevant generated metadata).
- Catalog inventory of schemas/tables/columns/types/nullability/defaults/identity, PK/FK/unique/check, index predicates/order, sequences/extensions, functions/definitions/owners/ACL/security/search_path, triggers and RLS flags/policies.
- Effective DB grants for each role, column-level grants, role flags and memberships.
- Required reference rows and hashes (no secrets or raw credentials in dump/report).

Use catalog-based comparison in addition to textual diff, to avoid false mismatches from dump ordering. Explicit normalization allowlist for migration metadata, intended administrative role names/environment and irrelevant formatting; never strip all GRANT/REVOKE or security settings from comparison. Every exception reviewed in ADR. Save a sanitized structural contract fixture/hash and reproducible inspection tool. Avoid data dumps with sensitive content in repository.

### 7.2 Fresh EF baseline

Create an empty database using only role provisioning then new EF baseline. Compare to reference DB from legacy installation:
- same final relational shape, constraints and indexes;
- same effective RLS/roles/function/trigger behavior;
- same required reference seed version IDs/digests and enabled flags, not just row counts;
- same existing query/store operations and invariants.

Do not infer a desired schema from projection models alone. Use final database/SQL as authoritative reference. Fix differences by adding explicit EF mapping or migration SQL; do not weaken comparison.

### 7.3 Existing database adoption (no destructive re-initialization)

Desired paths:

```mermaid
flowchart TD
    A[Migration runner preflight] --> B{Platform schema present?}
    B -->|No, truly empty| C[Apply InitialPlatformBaseline]
    B -->|Yes| D{Known migration history?}
    D -->|Yes| E[Verify history and schema contract]
    D -->|No, known legacy baseline| F[Explicit adoption command]
    F --> G{Exact expected schema and data invariants?}
    G -->|Yes| H[Record baseline history only]
    G -->|No| I[Stop, no DDL or history mutation]
    B -->|Unknown or partial state| I
    E --> J[Apply reviewed subsequent migrations]
    H --> J
    C --> J
    J --> K[Verify compatible schema / evidence]
    K --> L[Enable bootstrap and hosts]
```

Operational procedure for a populated prior release:
1. Identify exact supported legacy version. If earlier than target legacy baseline, use the **historical validated upgrade path** to reach it in a controlled maintenance window; never rerun fresh scripts on an existing DB.
2. Freeze admissions, disable new mutations/model sends as appropriate, drain or stop all affected hosts including dispatcher. Follow workflow-version strategy. Do not assume no outstanding receipts merely because no worker is running.
3. Back up PostgreSQL, matching Temporal state/history and key material; record recovery point and verify restore in a disposable environment. Never store keys/secrets in logs or source control.
4. Run read-only schema/data verification against a restored clone and then actual target under exclusive maintenance control. Verify correct DB identity/host/schema, known baseline structure/grants/functions/triggers and required reference data. Verify counts/digests/holds/receipts and no unsupported partial schema. A table-exists check is insufficient.
5. Execute explicit adoption mode. Under exclusive migration lock and transaction, recheck expected legacy contract and record the exact baseline migration ID/ProductVersion in the configured EF history table using provider-generated reviewed history SQL/equivalent trusted EF mechanism. Create history table with the correct provider shape/ACL if needed. Do not execute InitialPlatformBaseline.Up against existing matching tables. No changes to historical data. Do not manually invent a MigrationId or product version; derive from committed migration artifacts.
6. Verify history stamp and baseline schema unchanged. A second adoption attempt should report already adopted only if history and verified schema match; unknown or contradictory history fails closed.
7. Apply later reviewed forward migrations only if explicitly included in the approved release. After successful migration, verify schema compatibility, data invariants, RLS and grants.
8. Start compatible host versions, run read-only canaries and reconcile uncertain external outcomes; resume new sends/admissions only after checks.

Never auto-stamp based on existence of execution.runs, PostgreSQL connection or an environment boolean. No runtime adoption. No destructive fallback. If schema drift, unrecognized version, incomplete history or mismatch, stop and produce a repair plan; don't silently alter to expected shape.

History stamping mechanism is security/operational tooling, not exposed as public API. Require explicit operator command, approved baseline manifest, exact checks and audited target. Use one connection/transaction for transactional preflight/history operation under a single exclusive migration operation; coordinate no parallel migrator/legacy SQL. Keep a session advisory lock or provider-supported exclusive migration mechanism held for full operation (including when multiple transactions are required); test lock ownership and release on process failure. Do not rely on a lock taken on a closed/separate connection. DB migration owner privileges are isolated to job.

### 7.4 Data preservation assertions

Take before/after verification snapshots using bounded safe digests; for large DBs use streamed, ordered batch hashes rather than loading all sensitive data. Reports contain counts and hashes, not plaintext.

| Invariant | Required assertion |
|---|---|
| Published versions/deployments/definition keys | Exact IDs, canonical bytes/digests, timestamps, relationship and enable state unchanged |
| Run/step/admission identities | Exact fingerprint, deployment, input ref, result, step IDs/attempts, engine mapping unchanged |
| Outbox | Commands, sequence, state, leases and pending/dead records retained; do not create new starts |
| Approval | Pending/approved/rejected/expired decision records, exact artifact refs preserved |
| Model calls and immutable ledger | All call/price IDs, state, reserved/spent totals and original claim month preserved |
| Budget accounts and monthly budget | Same limits/revisions/blocked/spent/reservations, no recomputation/reset or duplicate trigger application |
| Tool receipts/reconciliation | Exact action ID/fingerprint/state, pending/unknown/confirmed outcomes and immutable evidence |
| Encrypted artifacts / credentials | Cipher bytes/key IDs/digests/metadata and decryptability with original test key unchanged |
| Membership, role/entitlement settings | All live grants/revoked state and revisions unchanged |
| Worker identity/topology | Logical pool assignments, credentials hashes, shard count and queue identity unchanged |
| Model catalog/MCP registrations | Canonical IDs/schema metadata, grants and connection revisions preserved |

### 7.5 Rollback doctrine

Prefer forward fix after successful schema application. Downgrading EF schema is not equivalent to undoing external business effects, usage, workflow history or accepted new writes. Never automatically execute destructive Down() or restore old DB and immediately resume external sends. A rollback must respect schema compatibility, backup, engine history and external side-effect reconciliation. For initial adoption no data mutation other than migration metadata is intended; removal of history is an explicit recovery decision, never generic rollback. Archive historical scripts read-only after cutover, preserve exact old release source and upgrade test fixtures.

## 8. Migration runner and deployment

### 8.1 Dedicated migrator

Create deployment-only Database.Migrations executable, separate from ControlPlane.Bootstrap and API/worker composition roots. Candidate commands (names may be adapted):

```text
verify --expected <known-schema-contract>
migrate
adopt-baseline --expected <legacy-baseline-id> --confirm
```

Do not expose commands on public API or worker. Deployment-only CLI is permitted; business management remains via APIs. No automatic adoption. Resolve sensitive connection through protected environment/secret manager, never command-line password logging or repo defaults. Explicit target identification, cancellation/time bounds, status, nonzero exit on failure, sanitized diagnostics, exclusive lock, migration history. Use approved schema owner and limited elevation only as migration requires; role provisioning remains separate.

Choose one production execution route:
- review generated idempotent SQL then execute via controlled migration job, or
- reviewed EF bundle/migrator with equivalent preflight/locking/adoption gates.

One authoritative migration chain in either case. Do not alternate independently running a bundle and raw SQL migration scripts for same schema. Provider-generated script idempotency checks applied migration history; it does NOT prove arbitrary legacy tables are compatible or mean an adoption can be skipped.

### 8.2 Compose startup / independent Execution Plane

Existing postgres init mount runs only for empty volumes; don't use it as active schema authority. Refactor services:

```mermaid
flowchart TD
    DB[PostgreSQL connectivity healthy] --> R[Deployment role provisioning]
    R --> M[Migration job: verify and apply]
    M --> B[Explicit bootstrap / fixture provisioning]
    B --> A[ControlPlane.Api]
    B --> W[Execution workers and dispatcher]
    T[Temporal healthy] --> W
    I[Identity DB / independent migrations] --> IA[Identity.Api]
```

- Remove normal mount of legacy deploy/postgres/*.sql from docker-entrypoint-initdb.d. A local role-only provisioning script is acceptable; no schema changes there.
- DB container health checks connectivity, not table creation by migrator (otherwise migration job waiting on service_healthy deadlocks).
- Bootstrap depends on migration success; workers depend on schema + provisioned grants and engine. Migration job exits only on success.
- API and worker readiness verify supported schema version/contract via bounded read permitted by role; they never apply migration. Grant safe minimal access to actual history/version marker if needed; no history write grant.
- Preserve named database/Temporal volumes. Starting upgraded Compose on a legacy volume without explicit adoption should fail clearly, not recreate or silently delete volume. Never run down -v on persistent target.
- Provide local Execution-only Compose profile or compose.execution.yaml + test harness in companion phase: same migration artifact, shared DB contract, Temporal, relevant workers and mock HTTP/MCP provider. No Control Plane API dependency after provisioning. Identity optional only when task auth doesn't require it. No direct Temporal start bypassing admission.
- Keep full Platform compose/demo as well. Every profile uses same schema migration logistics; no test-only weaker schema.

Illustrative local service dependency shape, not final Compose file:

```yaml
services:
  database-migrations:
    build:
      context: .
      target: database-migrations
    depends_on:
      postgres:
        condition: service_healthy
    restart: "no"
  bootstrap:
    depends_on:
      database-migrations:
        condition: service_completed_successfully
  execution-task-worker:
    depends_on:
      bootstrap:
        condition: service_completed_successfully
      temporal:
        condition: service_healthy
```

Use actual baseline worker names until worker consolidation is implemented. Production migration executed once through deployment pipeline (e.g. Kubernetes Job), with a restricted release identity and exclusive operation. Do not mount migration credentials into runtime deployments.

### 8.3 EF commands (target project names; adapt repo reality)

```bash
# Restore pinned repo tool manifest and packages.
dotnet tool restore
dotnet restore WionAgent.sln --locked-mode

# Scaffold baseline/change in development, not on production.
dotnet ef migrations add InitialPlatformBaseline \
  --project src/Persistence/Database.Migrations \
  --startup-project src/Persistence/Database.Migrations \
  --context PlatformDbContext

# CI checks model drift.
dotnet ef migrations has-pending-model-changes \
  --project src/Persistence/Database.Migrations \
  --startup-project src/Persistence/Database.Migrations \
  --context PlatformDbContext

# CI produces reviewable artifact.
dotnet ef migrations script --idempotent \
  --project src/Persistence/Database.Migrations \
  --startup-project src/Persistence/Database.Migrations \
  --context PlatformDbContext \
  --output artifacts/platform-migrations.sql
```

These are target commands; ensure correct SDK/tool/provider compatibility, actual project startup factory and artifact directories. A passing EF pending-model check does not detect drift in raw SQL-only functions, RLS or grants; catalog contract and integration tests remain mandatory.

### 8.4 Future schema changes: expand/contract

For subsequent Task Registry and Service Connections features:
1. Add entity/configuration and optional/additive database shape.
2. Scaffold, inspect and amend migration (SQL-only objects, constraints, grants).
3. Backfill data with explicit bounded strategy if needed; no live destructive conversion.
4. Deploy compatible readers/writers. Specify compatibility matrix for old/new binary and migration state.
5. Enable feature only after all relevant nodes are compatible.
6. Contract obsolete columns/objects in later release after telemetry/drain/backup and explicit approval.

No migration driven by tenant requests. Do not edit prior migrations when adding tasks. Update existing deployment/manifest pin checks separately where necessary in companion refactor.

## 9. Implementation sequence (reviewable commits)

Execute in order. Each phase must build and run relevant tests before next. Prefer small commits, preserve a green baseline. Record actual validation in docs/validation-persistence/README.md.

| Phase | Change | Gate |
|---|---|---|
| P0 | Baseline verification and exact source/schema inventory | Validated baseline + reference DB and authority matrix |
| P1 | Add shared Persistence project, exact entities/configurations and migration context | No runtime behavior/schema changes; mappings inventory verified |
| P2 | InitialPlatformBaseline, raw SQL security objects, role provisioning and schema comparison | Fresh EF database equivalent to legacy DB |
| P3 | Safe migration runner, explicit adoption and populated migration fixtures | Exact data/hash/permissions preserved; unknown baseline rejected |
| P4 | Consolidate scoped connection/transaction infrastructure and read mappings | Cross-plane query/command consistency; no DI role/cycle leaks |
| P5 | Update Compose, bootstrap and test fixture initialization to migrator | Fresh local + existing-volume adoption; Execution-only profile works |
| P6 | Full regression, security, fault/concurrency and migration tests | Real DB/Temporal evidence, all required tests pass |
| P7 | Archive historical scripts, docs and release gate | Single migration authority; no legacy startup path |

### P0 — Baseline audit

Run restore/build/unit and full E2E from actual v2.2. Inventory every final schema object and compare to historical scripts, role grants and actual live query/command paths. Archive known previous release install scripts checksums. Create populated fixtures with completed + failed + unknown model call, budget pending and settled, approved/pending gate, tool receipt, versioned publication, revoked grants, encrypted artifacts and prior provider credentials. Record safe hashes. If toolchain fails, report exact blocker; don't bypass baseline.

### P1 — Mappings

Introduce canonical entity configurations in shared project. Existing keyless read projections may remain until carefully moved. No migration automatically applied. Compile model, verify relational metadata and explicit mappings; no model-driven renames or new constraints. Preserve central package versions and lockfiles.

### P2 — Fresh install

Generate baseline, inspect SQL for exact schema and security objects. Build reference DB (legacy) and empty EF DB, run schema contract diff, role/function/RLS tests and required reference row digests. Preserve existing install sequence for comparison only.

### P3 — Adoption

Implement explicit verify/adopt/migrate modes, exclusive lock, least-privilege deployment identity and history validation. On legacy populated clone verify all baseline invariants, stamp and confirm no history/contents duplicated. Test bad baseline, partial schema, failure before commit, duplicate migrator contention. Apply one controlled test forward migration to prove future chain can work on adopted and fresh schema; don't ship artificial business tables in production.

### P4 — Runtime refactor

Move actual shared connection and mapping primitives; maintain existing workload role grants and trusted project selection. Keep raw SQL execution repositories, policies, locks, result handling and telemetry. Use read model only where useful, avoid forcing sensitive full-row reads. Review each changed query (tenant predicate, projection, pagination, parameterization, cancellation). Do not turn claims into EF SaveChanges retries.

### P5 — Deploy and tests

Replace fixture's direct execution of deploy/postgres SQL with actual migration artifact. Provision org/project separately (trusted disposable test setup); keep production permissions in run/worker path. Update Dockerfile, compose, smoke scripts, bootstrap docs, K8s migration job and readiness. Test database service health before schema init; confirm existing volumes not reset, idempotent migration startup, failure blocks bootstrap. All execution tests must run without starting Control Plane when they don't need API. Preserve full platform API tests.

### P6/P7 — Validation and final cleanup

Run all supported formats/checks §10, preserve previous tests and logs, no fake skips or changed assertions to hide regression. Archive legacy scripts under deploy/postgres/legacy or release fixtures; prevent normal mount/glob accidentally applying them. No dual-source migration process. Update AGENTS.md, README, architecture.MD, migration/runbook, deployment/test docs and companion refactor instructions. Document actual differences and known limitations.

## 10. Testing strategy and release criteria

### 10.1 Mandatory test matrix

Tests organized by responsibility; keep current test suite, add persistence tests backed by real PostgreSQL (not InMemory provider for RLS, lock, SQL or migrations). Prefer reuse existing Compose integration environment and actual role provisioning. Bound test deadlines, use isolated disposable DB/schema and explicit opt-in. No destructive commands against arbitrary configured DB.

| ID | Scenario | Required assertion |
|---|---|---|
| S01 | Canonical model vs actual schema | Every owned table mapped, correct names/types/defaults/nullability |
| S02 | Legacy reference vs EF fresh database | Constraints/FKs/delete actions/indexes equivalent; reviewed exceptions only |
| S03 | SQL-only objects | RLS ENABLE/FORCE, policies, triggers, functions, owners, search path and ACL equivalent |
| S04 | Required reference rows | Exact built-in model/price/version IDs/digests, topology defaults |
| S05 | EF model drift | Pending model changes cause CI failure |
| S06 | Raw-SQL schema drift | Missing/altered policy/function/trigger/grant is detected independently of EF model |
| M01 | Clean migration | Empty role-provisioned DB migrates and bootstrap works |
| M02 | Repeat migration | No duplicate DDL/reference seed/ledger effect; known history no-op |
| M03 | Valid populated legacy adoption | Baseline history stamped without rerunning DDL; all §7.4 data preserved |
| M04 | Adopt rejected | Wrong DB/version, partial schema, missing RLS, mismatched digest or unknown history fail before mutation |
| M05 | Forward migration | Same new migration succeeds on fresh and adopted DB with identical resulting contract |
| M06 | Interruption | Migration/adoption failure before commit leaves consistent state; deterministic recovery |
| M07 | Concurrent jobs | Exclusive migration/adoption; no competing DDL/history writes |
| M08 | Role isolation | Runtime/control cannot run DDL/history updates, bypass RLS or assume migration role |
| M09 | Existing volume | Upgrade preserves database and Temporal volume identities; no reset/delete |
| T01 | Scoped EF reads | Organization/project predicates plus RLS; unauthorized row absent |
| T02 | Scoped raw SQL | Cross-tenant request denied, composite keys and foreign constraints preserved |
| T03 | Pool reuse | Alternate tenants with small/size-1 pool; cancellation/error/reset does not leak scope |
| T04 | Privilege coverage | Column-level grants and immutable data protections; no PUBLIC access escalation |
| T05 | EF + raw SQL transaction | Same connection/transaction, atomic commit/rollback and read-your-writes where needed |
| T06 | Separate planes | Control API down; admitted runs complete via Execution Plane, full shared migration lifecycle |
| T07 | Worker fence | Wrong worker/pool/project/stale attempt fails; release and duplicate identity correct |
| F01 | Budget concurrent reserve | Atomic org/project/run/month cap; no overspend or duplicate ledger event |
| F02 | UTC month rollover | Pending hold settles to original claim month; exact totals and revisions |
| F03 | Trigger integrity | Duplicate ledger insert/no insert doesn't apply delta twice; SQLSTATE W1901 preserved |
| F04 | Immutable rows | UPDATE/DELETE denied for publication, ledger, audit and tool reconciliation as established |
| D01 | Outbox atomicity | Admission + command commit together; duplicate start ACK safe |
| D02 | Worker crash | Before/after claim, external effect/ACK loss: no duplicate send and holds preserved |
| D03 | Approval | Native signal/update, wait/timeout/reject/cancel paths unchanged |
| D04 | Provider/MCP | Adapter and scoped registry regressions, real v2.2 internal OAuth/MCP sample |
| D05 | Artifact/credential | Ciphertext identical after adoption, original test key works; wrong scope/key fails |
| D06 | E2E | All old dynamic workflow, mock, org/governance and identity demos pass on EF-provisioned DB |
| O01 | Startup | Migrator failure prevents bootstrap and host readiness; runtime does not migrate |
| O02 | Deployment compatibility | Known supported schema accepted, incompatible schema fails closed with clear diagnosis |

Assert durable database state, external receive counts, ledger totals and receipt identities, not only HTTP status or exception type. Prefer real concurrent transactions and fault injection at commit/claim boundaries. Include lock contention/deadlock regression and rollback/cancellation tests; record measured test constraints. No benchmark claims without measured workload.

### 10.2 Verification commands

Adapt to actual checked-out tests and build configuration. Preview E2E script uses --no-build without explicit Configuration: align Release build and test invocation before trusting results.

```bash
dotnet --info
docker info
docker compose version
dotnet tool restore
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore

dotnet test tests/WionAgent.Workflow.UnitTests -c Release --no-build --no-restore
dotnet test tests/WionAgent.Runtime.UnitTests -c Release --no-build --no-restore
dotnet test tests/WionAgent.Persistence.IntegrationTests -c Release --no-build --no-restore
# update existing runner to use explicit configuration and same migrated database.
CONFIGURATION=Release bash tests/run-e2e.sh

docker compose config
docker compose up -d --build --wait
docker compose ps -a
# Existing validated v2.2 demos and identity smoke; execution-only tests.
```

The new persistence integration project/runner may require its own explicit environment opt-in and isolated fixture. Do not accidentally run against default production DSN. Review SQL migration artifact; execute fresh and populated upgrade tests against PostgreSQL version used by baseline. Run actual built Compose containers and E2E, not just YAML syntax.

### 10.3 Required release evidence

- Baseline commit/archive hash and target commit, real SDK/provider/PostgreSQL/Temporal versions.
- Locked restore/build, unit/integration/E2E counts, failures/skips.
- Schema inventory/reference vs fresh/adopted diff and reviewed allowlist.
- Required reference row and published data hash verification, before/after counts and budget/receipt conservation.
- RLS/grants/function/trigger evidence, migration failure/lock and privilege tests.
- Successful migration job, bootstrap, Execution-only test and full Platform demo logs.
- Existing schema/version compatibility matrix, migration artifact checksum, change/rollback instructions.
- Explicit untested scenarios and operational limitations.

**Do not report completed refactor, verified release or production readiness if required tests cannot actually run.** Document blockers accurately. No fake test reports or modified assertions that weaken invariants.

## 11. Operational rules and maintainability

| Rule | Implementation expectation |
|---|---|
| One authority | All platform schema changes represented by committed migrations and reviewed SQL fragments |
| No runtime migration | No Database.Migrate/EnsureCreated in production platform hosts |
| Separate Identity | Identity migrations own identity DB only; no OpenIddict entities in PlatformDbContext |
| No privilege escalation | Schema-owner credentials only job; least privilege control/runtime |
| No drifting objects | EF model drift plus independent PostgreSQL security object/schema contract checks |
| No legacy replay | Historical scripts used only validated upgrade/adoption/comparison paths |
| No hidden behavior change | Existing canonical text, precision, IDs, triggers, error states and transaction boundaries must remain |
| Bounded resources | One data source per compatible role per process, not per tenant; no unbounded query/materialization |
| Dependency clarity | Migrations excluded from normal hosts; persistence not coupled to MAF/Temporal |
| Performance by evidence | Do not introduce EF tracking for hot commands or broad query includes; measure changed path |

Persist migration files in source control. New feature migration PR includes relational diff, PostgreSQL objects/grants, forward/backward compatibility and integration coverage. Review destructive operations explicitly; no "fix" by removing a migration from already deployed history. Keep schema compatibility docs up to date; production configuration should fail closed for missing/incompatible DB rather than fall back to local connection strings.

### 11.1 Operational handoff

Document:
- Fresh local install.
- Upgrade known legacy release to adopted baseline.
- Restore/reconcile procedure for backup recovery with Temporal and side-effect state.
- How to verify readiness, migration history and compatibility.
- Identity migration ownership.
- How to introduce next task schema migration (EF commands, review and tests).
- Deployment-only role provisioning and KMS/secret injection, without any real credential values.

## 12. Acceptance checklist

- [ ] Actual validated baseline established; source and final legacy schema inventory recorded.
- [ ] Shared persistence assembly has exact relational mappings, no host/adapter dependencies.
- [ ] Platform migration DbContext + one history and snapshot; runtime read contexts not migration authorities.
- [ ] Role provisioning and migrations separate; no embedded production/demo passwords.
- [ ] Fresh schema equivalent to legacy footprint including RLS, grants, functions, triggers and seed metadata.
- [ ] Populated legacy adoption succeeds only after exact verification; data and immutable bytes preserved.
- [ ] Later migration works on both fresh/adopted chain.
- [ ] Runtime roles cannot perform migrations or bypass RLS.
- [ ] Scoped connection/transaction paths shared and verified.
- [ ] Raw SQL atomic semantics, locks, receipts and budget trigger unchanged.
- [ ] API/worker startup never migrates; migration failure blocks bootstrap.
- [ ] Execution-only tests and full E2E use same migration artifact.
- [ ] Regression, concurrency, security and migration tests pass on actual PostgreSQL/Temporal.
- [ ] Legacy scripts archived, no competing normal initialization.
- [ ] Documentation, generated SQL/bundle, checksums, validation report and compatibility/rollback plan current.

## 13. Codex execution prompt

Place this file in the repository, for example docs/refactoring/database-migration-and-persistence.md.

> Act as the Staff Engineer responsible for WionAgent database schema ownership, shared persistence and safe migration. Read AGENTS.md and this specification end-to-end. Inspect the actual validated v2.2 source, final database schema, historical SQL scripts, current ControlReadContext and Npgsql execution stores. Establish a green baseline and record evidence before modifying anything. Execute P0–P7 sequentially in small reviewable commits. Create the canonical shared Persistence.PostgreSql model, the sole platform Database.Migrations project, and explicit fresh/adoption deployment paths. Preserve PostgreSQL-specific security objects, grants, trigger semantics, transaction ordering and all historical data/content hashes. Do not replace atomic raw SQL with generic EF writes, weaken tenant scope or introduce an alternative workflow engine. Keep Identity database independent. Update Compose, bootstrap, worker/readiness and integration fixtures to use the same migration authority; demonstrate Execution Plane independent of Control Plane API. Fail closed on unknown legacy schema; never re-run baseline DDL on a populated target or mark baseline history before verified equivalence. Test fresh and populated migration, drift, RLS/privileges, concurrency, budget/receipts, worker failures and complete demos. Report actual commands/results and blockers. Do not claim a validated release until all required gates pass. After acceptance, continue with the separate execution worker/declarative task specification rather than implementing new task schemas during baseline migration.

**Commit review question:** Does this change alter any authority, state transition, lock, canonical byte sequence or externally visible outcome? If yes, stop and record/review a separate ADR rather than smuggling it into schema consolidation.

## 14. Reference documentation

- EF Core separate migration project: https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/projects
- EF Core migration management: https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/managing
- EF Core applying migrations and deployment artifacts: https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying
- EF Core shared/external transactions: https://learn.microsoft.com/en-us/ef/core/saving/transactions
- PostgreSQL row security: https://www.postgresql.org/docs/17/ddl-rowsecurity.html

Verify provider/tool capabilities against the versions pinned in the actual repository before implementation. These examples are a specification, not code already integrated or tested against WionAgent.

---

End of implementation specification.
