# AGENTS.md

<!-- BEGIN WIONAGENT CONTROL PLANE RULES -->

## Overview

WionAgent Control Plane is a modular monolith with a single Web API host.
Apply these instructions to Control Plane code, its tests and related shared persistence changes.
Keep Execution Plane workers independently buildable and testable.

Before editing, read the applicable repository instructions and inspect the closest working slice.
For phased refactoring, read `docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md` and the
previous phase report when available. Implement only the requested phase. This block already
covers the P0 instructions. Merge missing rules once and preserve unrelated repository guidance.

## Tech Stack

- .NET 10, ASP.NET Core Minimal APIs, EF Core 10, Npgsql and PostgreSQL with snake_case naming.
- FluentValidation for request validation and the existing `Result<T>` for expected failures.
- Preserve the current authentication, authorization, OpenAPI, Serilog and OpenTelemetry setup.
- Use the SDK and package versions pinned by the repository. Keep upgrades separate.

## Architecture

Use Vertical Slice Architecture, manual CQRS and a rich domain model for business invariants.
Keep these four modules in the same Control Plane host.

| Module | Owns |
|---|---|
| Definitions | Agent, workflow and capability drafts, editing rules and version content |
| Resources | Model catalog, connections, MCP registry, credential references and knowledge metadata |
| Governance | Membership, permissions, policies, grants, guardrails and budget configuration |
| Deployment | Dependency resolution, compilation, publication, release and run API coordination |

- Domain owns valid state transitions. Use factories, value objects and behavior methods.
  Keep business state setters private. Keep EF, HTTP, DI, logging and provider code outside Domain.
- Features owns endpoints, requests, responses, validators, handlers and manual DTO mapping.
- Infrastructure owns provider adapters, persistence mapping and module registration support.
- A module may use its own Domain and Infrastructure. Use narrow contracts for cross-module calls.
  Never expose tracked entities, DbContext or IQueryable across a module boundary.
- Keep shared Data independent of Control Plane modules. Use the existing storage model.
  If storage rows are separate, restore the aggregate and map only permitted changes back.
- Keep API composition in the host. Preserve existing route, auth, status and payload contracts.

## Project Structure

Follow the actual repository naming and paths. The target layout is relative to the repository root.

- `src/ControlPlane/ControlPlane.Api/` contains the host, DI composition and middleware.
- `src/ControlPlane/ControlPlane.Contracts/` contains shared module contracts and DTOs.
- `src/ControlPlane/Modules/<Module>/<Module>.Domain/` contains pure business logic.
- `src/ControlPlane/Modules/<Module>/<Module>.Features/` contains vertical slices.
- `src/ControlPlane/Modules/<Module>/<Module>.Infrastructure/` contains adapters and mappings.
- `src/Persistence/Persistence.PostgreSql/` contains shared Data, contexts, scope and transactions.
- `src/Persistence/Database.Migrations/` owns the platform snapshot, migrations and runner.
- `tests/` contains domain, architecture, integration, persistence and runtime regression tests.

Keep Data and Migrations outside both planes. Reuse the existing migration authority and history.
Do not add per-module migrations, edit applied migrations or run schema changes at API/worker startup.

## File Naming

Under `<Module>.Features/Features/<Area>/<UseCase>/`, use these names.

| File | Contents |
|---|---|
| `<UseCase>.Endpoint.cs` | Command `<UseCase>ApiEndpoint` or query `<UseCase>Endpoint` and local DTOs |
| `<UseCase>.Handler.cs` | `I<UseCase>Handler` and its single `<UseCase>Handler` implementation |
| `<UseCase>.Validator.cs` | `<UseCase>RequestValidator` |
| `<UseCase>.Mapping.cs` | `<UseCase>MappingExtensions` for two or more mappings or one complex mapping |

- Use verb-object names such as `UpdateAgentDraft` and `GetAgentDraft`.
- Use `Features/Shared/Routes/RouteConsts.cs` and `Features/Shared/Errors/<Module>Errors.cs`.
- Keep domain errors with their owner. Reuse stable error codes.
- Put shared response records in the nearest common feature folder.

## Code Conventions

- Use file-scoped namespaces, UTF-8, LF, four spaces, no trailing whitespace and a final newline.
- Use positional records for DTOs, primary constructors for DI and internal sealed implementations.
  Expose types required by contracts, cross-project access or endpoint and validator discovery.
- Use Allman braces on every control-flow block, including a single guard return.
- For declarations with two or more parameters, put each on a separate line after the opening
  parenthesis. Apply this to records, constructors, methods and interfaces.
- Keep short calls inline. Put each operator of a multi-step LINQ chain on its own line.
- Keep a result assignment next to its guard. Leave one blank line after a guard before the
  next step, between logical stages, between members and between types. Keep `else`, `catch`
  and `finally` adjacent to the preceding closing brace.
- Aim for 100 columns of C# and cap ordinary lines at 120. Preserve literal and protocol values.
- Limit English comments to 100 columns including indentation. Explain non-obvious decisions.
  Place XML summary tags and description on separate lines.

```csharp
/// <summary>
/// Rejects changes based on a stale draft revision.
/// </summary>
public Result<long> UpdateInstruction(
    string instruction,
    long expectedRevision)
{
    if (!IsEditable)
    {
        return AgentErrors.DraftNotEditable;
    }

    if (expectedRevision != Revision)
    {
        return AgentErrors.RevisionConflict;
    }

    if (string.IsNullOrWhiteSpace(instruction))
    {
        return AgentErrors.InvalidInstruction;
    }

    Instruction = instruction;
    Revision++;

    return Revision;
}
```

### When to split a class

- Move invariants into aggregate behavior. Extract a pure domain service for rules spanning owners.
- Separate compilation, serialization and provider integration from handler orchestration.
- Keep a small, single-use helper private and static. Extract shared logic when the consumers
  have the same business rule and reason to change.
- Review handlers over 60 logical lines, classes over 200 lines or constructors with more than
  five dependencies. Treat these as review signals. Split only along clear responsibilities.

## Patterns We Use

- Use `IApiEndpoint.MapEndpoint(WebApplication app)`, `RouteConsts` and a static `Handle` method.
  Bind input explicitly where needed. Inject the validator and handler as endpoint parameters.
- Validate request shape with FluentValidation. Return the existing validation problem response.
  Keep business validation in the domain even when the request validator checks similar input.
- Use one internal handler interface extending `IHandler` and one internal sealed implementation
  in the same file. Use `Task<Result<T>> HandleAsync(...)` with `CancellationToken cancellationToken`
  last. Forward cancellation through every asynchronous operation that accepts it.
- Use the existing Result API and HTTP error mapper. Preserve the current error wire format.
  Map only known persistence conflicts to business errors. Propagate unexpected failures.
- Use manual extension methods for mapping. Project simple queries directly to DTOs.

### Commands and queries

- Inject the scoped EF Core DbContext directly into both command and query handlers.
- Commands load tracked state, invoke domain behavior, check the result, apply allowed changes
  and call `SaveChangesAsync`. Persist required audit and outbox entries atomically.
- Queries use `AsNoTracking()`, trusted scope filters, server-side projection, bounded paging
  and deterministic ordering with a unique tie-breaker. Avoid N+1 queries.
- Enforce optimistic concurrency with the existing revision or token. Check the caller's version
  and preserve the EF original value. Rely on database constraints for uniqueness under races.
- Use raw SQL only when EF Core and its provider cannot express the required semantics.
  Parameterize it in Infrastructure or shared Data. Record the limitation and add a PostgreSQL test.
  Preserve existing Execution Plane atomic operations.

### Transaction and runtime boundaries

- Resolve actor, organization and project from verified server context. Preserve RLS and live grants.
  Bind scope on the same connection and transaction as the EF operation.
- Keep one commit owner. When several contexts participate, share the same connection and
  transaction. Roll back failed operations. Keep external calls outside database transactions.
- Publish immutable versions with exact dependency pins and canonical digest. Protect the final
  permission and revision checks through commit. Keep publication and run admission separate.
- Use existing runtime contracts for admission, cancellation and approvals. Leave execution
  leases, receipts, budget reservations and ledger writes with their current owners.
- Preserve idempotency keys, fingerprints and lock order. Never blindly retry an uncertain commit.
- Keep credentials in the existing secret store. Never log secrets, tokens, prompts or full payloads.

## Patterns We Do NOT Use

- Repositories, generic CRUD services or Unit of Work wrappers around DbContext.
- MediatR, other mediators, AutoMapper or other mapping libraries.
- Exceptions for expected business outcomes, duplicate Result types or `[FromServices]`.
- Raw SQL in Features, direct writes to another module's tables or duplicate migration histories.
- New interfaces for every helper or internal HTTP calls between in-process modules.

## Testing

- Use xUnit and name tests `[Method]_[Scenario]_[ExpectedResult]`.
- Unit-test domain transitions and rejected mutations. Use seeded Bogus for repeatable data
  and Moq for external boundaries where needed.
- Use PostgreSQL Testcontainers, the real migration runner and a non-owner runtime role.
  Use WebApplicationFactory for HTTP, DI, validation and policy tests.
- Use Respawn only on disposable fixture databases. Preserve migration history and required seeds.
  Isolate tests in separate databases when reset would violate immutable data protections.
- Never mock DbContext or substitute EF InMemory, SQLite or EnsureCreated for migration tests.
- Test success, validation, denied access, cross-project isolation and rollback for changed slices.
  For competing writes use separate contexts and connections, a bounded barrier and a fresh reader.
- Verify fresh install, populated upgrade and repeat migration for persistence changes.
  For publishing changes, verify runtime reads the exact manifest with the Control Plane host stopped.
- Use NetArchTest.Rules and project reference checks for boundaries. Use Roslyn tests for naming,
  comments, braces, line breaks, blank lines, class responsibilities and SQL placement.
  Apply F01–F14 from the refactor plan when available. Keep size thresholds advisory.
- Run the affected build, unit, architecture, integration, regression and format checks.
  Use the repository's solution path with `dotnet format --verify-no-changes`.
  Report commands, passed/failed/skipped counts and any unverified work.
  If Docker is unavailable, mark PostgreSQL tests blocked and run the independent checks.

## DI Registration

- Compose `AddDefinitionsModule`, `AddResourcesModule`, `AddGovernanceModule` and
  `AddDeploymentModule` once in the host. Each module registers its Infrastructure dependencies.
- Reuse `RegisterHandlersFromAssemblyContaining`, `AddValidatorsFromAssembly` and
  `RegisterApiEndpointsFromAssemblyContaining` or the repository's existing equivalents.
- Scan the correct Features assembly, including internal handlers. Resolve handlers and contexts
  per scope. Verify every endpoint is mapped exactly once and no singleton captures scoped services.

<!-- END WIONAGENT CONTROL PLANE RULES -->
