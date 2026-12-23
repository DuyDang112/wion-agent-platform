# Control Plane P2 — khung module và GET draft

Baseline là working tree trên HEAD `e16549ced849e5c7fcef625b25d2c847445ae1c2`, gồm [P0](WIONAGENT-CONTROL-PLANE-PHASE-0.md) và [P1](WIONAGENT-CONTROL-PLANE-PHASE-1.md). P2 chuyển đúng một use case trong [đặc tả](WIONAGENT-CONTROL-PLANE-REFACTOR.md). API tiếp tục chạy trong một host.

## Project graph

| Thành phần | Dependency trực tiếp mới |
|---|---|
| [ControlPlane.Api](../../src/ControlPlane/ControlPlane.Api/WionAgent.ControlPlane.Api.csproj) | Bốn Features, ControlPlane.Contracts, BuildingBlocks.Infrastructure. Các adapter runtime và shared Data hiện có vẫn phục vụ route cũ. |
| [ControlPlane.Contracts](../../src/ControlPlane/ControlPlane.Contracts/WionAgent.ControlPlane.Contracts.csproj) | Không có project, package hoặc framework reference. Chứa `DraftDetail` và `DraftSummary`. |
| [Definitions](../../src/ControlPlane/Modules/Definitions) | Features → Definitions.Domain, Definitions.Infrastructure, Contracts, BuildingBlocks.Infrastructure, Persistence.PostgreSql. Domain → BuildingBlocks.Domain. Infrastructure → Persistence.PostgreSql và DI abstractions. |
| [Resources](../../src/ControlPlane/Modules/Resources), [Governance](../../src/ControlPlane/Modules/Governance), [Deployment](../../src/ControlPlane/Modules/Deployment) | Mỗi Features → Infrastructure cùng module và BuildingBlocks.Infrastructure. Domain và Infrastructure đã có project riêng. Ba module chưa có use case để di chuyển trong P2, nên Infrastructure chỉ cung cấp điểm đăng ký. |
| [BuildingBlocks.Infrastructure](../../src/BuildingBlocks/Infrastructure/WionAgent.BuildingBlocks.Infrastructure.csproj) | Thêm FluentValidation.DependencyInjectionExtensions 12.1.1 để dùng `AddValidatorsFromAssembly`. HTTP result mapper và endpoint discovery dùng chung ở đây. |
| [Persistence.PostgreSql](../../src/Persistence/Persistence.PostgreSql/WionAgent.Persistence.PostgreSql.csproj), [Database.Migrations](../../src/Persistence/Database.Migrations/WionAgent.Database.Migrations.csproj) | Graph hiện tại ngoài hai plane. Không thêm migration, write context module, DB role hoặc pool theo project. Identity và worker composition giữ nguyên. |

[ControlPlaneRegistration.cs](../../src/ControlPlane/ControlPlane.Api/ControlPlaneRegistration.cs) gọi `AddDefinitionsModule`, `AddResourcesModule`, `AddGovernanceModule` và `AddDeploymentModule` một lần. [VerticalSliceRegistration.cs](../../src/BuildingBlocks/Infrastructure/Http/VerticalSliceRegistration.cs) tự tìm implementation internal và đăng ký interface cụ thể với scoped lifetime, dùng scanner FluentValidation có hỗ trợ internal validators, và đăng ký endpoint stateless đúng một lần. `IApiEndpoint.MapEndpoint` nhận `IEndpointRouteBuilder` để map vào route group đã mang filter project, kể cả legacy alias. GET chỉ có tham số route kiểu `Guid`, nên dùng constraint `:guid` như baseline. Ca test quét lặp xác minh một internal FluentValidation validator, một handler và một endpoint với lifetime tương ứng.

[ModuleArchitectureTests.cs](../../src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests/ModuleArchitectureTests.cs) kiểm tra 12 project module, các cạnh được phép, feature-only reference từ host, Contracts thuần, cấm reference sang internals module khác và phát hiện project cycle. Roslyn P1 tiếp tục kiểm tra source cũ và chạy semantic checks trên bốn Features assembly.

## Hợp đồng GET draft

- Route chính là `GET /v1/organizations/{org:guid}/projects/{project:guid}/drafts/{id:guid}`. Alias `GET /v1/drafts/{id:guid}` vẫn chỉ bật trong chế độ local/dedicated. Đã gỡ registration và phương thức GET cũ trong [DraftEndpoints.cs](../../src/ControlPlane/ControlPlane.Api/Features/Drafts/DraftEndpoints.cs) và [DraftQueries.cs](../../src/ControlPlane/ControlPlane.Api/Features/Drafts/DraftQueries.cs). List draft, draft commands và publication tiếp tục đi qua code cũ.
- [GetDraft.Endpoint.cs](../../src/ControlPlane/Modules/Definitions/Definitions.Features/Features/Drafts/GetDraft/GetDraft.Endpoint.cs) đi qua bearer authentication, immutable scope từ project middleware, policy `read` và filter project active hiện hành. [GetDraft.Handler.cs](../../src/ControlPlane/Modules/Definitions/Definitions.Features/Features/Drafts/GetDraft/GetDraft.Handler.cs) dùng `IQueryHandler<Guid, DraftDetail>` và scoped `ControlReadDbContext` trực tiếp, truy vấn no-tracking theo org/project/id rồi chiếu DTO. Luồng đọc vẫn trả draft workflow, agent, task và draft archived. Các mã quan sát được gồm 200, 401, 403, 403 `project_inactive` và 404 `resource_not_found`.
- Scoped context dùng cùng `wion_control` data source của API. [ScopedReadConnectionInterceptor.cs](../../src/Persistence/Persistence.PostgreSql/Reads/ScopedReadConnectionInterceptor.cs) bind scope trên mỗi lần EF mở connection async, dùng chung primitive `set_config` với đường cũ. Queries vẫn có tenant predicate và PostgreSQL RLS. Read-only guard của P1 vẫn chặn SaveChanges. Không tạo DB transaction mới hay thêm write path.
- OpenAPI P1 và P2 được chụp từ hai lần chạy host với PostgreSQL Testcontainers. So sánh JSON đã parse cho kết quả bằng nhau với **95 path, 115 operation và 110 schema**. Chỉ thứ tự key của object `paths` thay đổi khi serialize. `DraftDetail` và `DraftSummary` chuyển assembly sang Contracts. [ControlPlaneSchemaIds.cs](../../src/ControlPlane/ControlPlane.Api/Infrastructure/Http/ControlPlaneSchemaIds.cs) giữ schema ID lịch sử. Legacy alias cũng được gọi thật và trả cùng payload và OpenAPI operation như route scoped.

## Kiểm tra và cách chạy lại

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore

WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
  dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests \
  --no-build --no-restore --filter 'Phase=P1|Phase=P2|FullyQualifiedName~ControlP0CharacterizationTests'

dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
WION_TEST_CONTROL_P1=true dotnet test src/Persistence/tests/WionAgent.Persistence.IntegrationTests \
  --no-build --no-restore --filter Phase=P1
bash src/Persistence/tests/run.sh \
  --filter 'FullyQualifiedName~PlatformMigrationTests|FullyQualifiedName~ScopedPersistenceTests'
bash src/ControlPlane/tests/run.sh \
  --filter 'FullyQualifiedName!~ControlP0CharacterizationTests&FullyQualifiedName!~ControlP1HttpTests&FullyQualifiedName!~ControlP2'
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore
dotnet test src/ExecutionPlane/tests/WionAgent.Runtime.UnitTests --no-build --no-restore

dotnet format WionAgent.sln --verify-no-changes --no-restore --include \
  src/BuildingBlocks/Application/Cqrs/IHandler.cs src/BuildingBlocks/Infrastructure/Http \
  src/ControlPlane/ControlPlane.Contracts src/ControlPlane/Modules \
  src/ControlPlane/ControlPlane.Api/Infrastructure/Http/ControlPlaneSchemaIds.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests/ModuleArchitectureTests.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests/StyleSource.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests/ControlPlaneStyleTests.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP2*.cs \
  src/Persistence/Persistence.PostgreSql/Reads/ControlReadDbContext.cs \
  src/Persistence/Persistence.PostgreSql/Reads/ScopedReadConnectionInterceptor.cs
dotnet format WionAgent.sln --verify-no-changes --no-restore
```

| Kiểm tra | Kết quả |
|---|---|
| Locked restore và build | PASS, .NET SDK 10.0.405, 0 lỗi và 7 cảnh báo NU1903 đã có từ YamlDotNet 16.3.0. |
| Control P0–P2 Testcontainers `postgres:17.4` | 11 pass / 0 fail / 0 skip. Gồm 3 P0, 2 P1 và 6 P2, với host DI/scopes, route metadata, live auth, legacy alias và DDL bị từ chối ở hai role. |
| Architecture và Roslyn | 60 pass / 0 fail / 0 skip. Gồm 50 P1 và 10 P2. |
| Persistence P1 Testcontainers | 9 pass / 0 fail / 0 skip. |
| Legacy migration và scoped Persistence Compose | 3 pass / 0 fail / 0 skip. |
| Control Plane Compose và browser | 19 pass / 0 fail / 0 skip. Browser smoke qua sign-in, drafts/publication, admission recovery và sign-out. |
| Workflow và Runtime unit | 91 và 74 pass, 0 fail, 0 skip. |
| Tổng xUnit | 267 pass / 0 fail / 0 skip. |
| Format code P2 trong lệnh `--include` | PASS. |
| Format toàn solution | Exit 2 với 2.780 diagnostic còn lại, giảm một so với P1. Đối chiếu theo file, loại lỗi và message không có diagnostic mới. |

Chưa chạy root E2E với OIDC thật, suite Identity, worker/Temporal integration và real-provider. P2 không tạo migration hay đổi schema. Khi rollback, chuyển lại đồng thời phần map GET cũ và bỏ map module cho route đó, rồi hoàn nguyên DTO/schema-ID, DI/module projects và lock files nếu gỡ toàn phase. Payload, URL, dữ liệu đã lưu và schema tương thích với binary P1, nên rollback không cần thao tác database.
