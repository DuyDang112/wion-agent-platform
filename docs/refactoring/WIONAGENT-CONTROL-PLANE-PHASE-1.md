# Control Plane P1 — fixture, mapping và chốt style

Baseline là working tree trên HEAD `e16549ced849e5c7fcef625b25d2c847445ae1c2`, có sẵn thay đổi từ P0 và các thay đổi của hai plane ghi trong [báo cáo P0](WIONAGENT-CONTROL-PLANE-PHASE-0.md). P1 giữ [đặc tả](WIONAGENT-CONTROL-PLANE-REFACTOR.md), migration authority, schema và các endpoint hiện hành. Context ghi mới chỉ được gọi từ kiểm thử. Các route Control Plane vẫn dùng handler, policy và transaction hiện hành.

## PostgreSQL và HTTP

- [PlatformTestPostgres.cs](../../src/Persistence/tests/PlatformTestPostgres.cs) cung cấp PostgreSQL Testcontainers `postgres:17.4` với cổng động cho collection của từng suite. Mỗi case tạo database trống riêng, provision `wion_control` và `wion_runtime` bằng [local-roles.sql](../../deploy/postgres/provisioning/local-roles.sql), rồi dùng [MigrationProcess.cs](../../src/Persistence/tests/MigrationProcess.cs) chạy executable migrator. Owner chỉ xuất hiện ở bước migration, seed, fault injection hoặc reset trên fixture. Kết thúc collection, Testcontainers dọn toàn bộ database cùng container.
- [ControlP1Factory.cs](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP1Factory.cs) dùng `WebApplicationFactory<Program>`. Host configuration đặt connection cho Control trước khi đăng ký service. Test DI thay pool runtime, identity operator và key mã hóa bằng cấu hình riêng của fixture. Local bearer, membership, policy, scoped query, startup check và runtime authorization chạy theo code thật. Chỉ thêm friend assembly của integration test vào API để truy cập `Program`.
- [ControlP1Database.cs](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP1Database.cs) seed hai org, ba project A1/A2/B, và draft cùng ID với dữ liệu khác nhau. Dùng `DemoPublisher` để có profile bất biến, entitlements và operator credential thật của fixture. Test xác minh 401 khi thiếu bearer, 403 khi thiếu quyền hoặc vừa bị revoke, và đọc đúng từng project trong cùng phiên HTTP. GET operations đi qua runtime role với operator credential đã seed.
- Respawn chỉ xóa `control.drafts` trên DB disposable đã migrate. Reset trước seed khi chưa có host phục vụ request. Case reset thêm kiểm chứng loại drafts, giữ audit bất biến, project members, catalog, deployment và migration history. Sau reset chạy managed verifier, seed draft và mở host mới để đọc lại. Các case migration và fault có DB riêng, không cần tắt trigger hoặc RLS.

## Mapping và transaction

[ControlWriteDbContext.cs](../../src/Persistence/Persistence.PostgreSql/Writes/ControlWriteDbContext.cs) mở connection bằng `ScopedPostgresConnection` với project scope đã xác minh. Context dùng chung [draft/audit mapping](../../src/Persistence/Persistence.PostgreSql/Configurations/ControlMappings.cs), giữ PK/index/default/provider type, và đặt `Revision` là concurrency token trong write model. Tracked writes bị giới hạn theo scope. Audit chỉ append. Tracked write draft giữ nguyên cột publication, owner ghi publication vẫn là publisher hiện tại. Context hẹp không đưa principal entities project/deployment vào change tracker, còn các FK chuẩn tiếp tục do PostgreSQL và migrator quản lý.

[ControlReadDbContext.cs](../../src/Persistence/Persistence.PostgreSql/Reads/ControlReadDbContext.cs) tiếp tục dùng 11 keyless projections và chặn cả hai đường SaveChanges. Parity test ban đầu phát hiện read model chưa mang precision/scale và cách dựng canonical model bằng `new ModelBuilder()` thiếu conventions Npgsql cho nullability. P1 dùng conventions của provider để lấy metadata ánh xạ và copy nullability, precision và scale cho projection. Mapping chuẩn, DDL và history giữ nguyên. [P1MappingParityTests.cs](../../src/Persistence/tests/WionAgent.Persistence.IntegrationTests/P1MappingParityTests.cs) kiểm tra projection/column, type, nullability, precision, scale, converter và metadata ghi, đồng thời xác minh `HasPendingModelChanges() == false`.

- [P1MigrationTests.cs](../../src/Persistence/tests/WionAgent.Persistence.IntegrationTests/P1MigrationTests.cs) chạy fresh install và đọc bằng cả hai role non-owner. Case upgrade dựng mốc managed trước `20261221081947_InitialPlatformBaseline` từ đúng migration artifact EF, cấp quyền SELECT history như runner, seed draft revision 7 cùng published version/deployment, rồi chạy **migrator CLI** nâng lên `ParallelActivations`. Kiểm tra ID, revision, bytes canonical, digest và đọc runtime sau nâng cấp. Case rerun so history và toàn bộ fingerprint từ `Sql/SchemaContract.sql`, gồm grants, RLS và triggers.
- [P1WriteContextTests.cs](../../src/Persistence/tests/WionAgent.Persistence.IntegrationTests/P1WriteContextTests.cs) buộc pool size một, xác minh cùng backend PID qua A1 → B → A2 → A1 và unbound checkout. Test bỏ query filter EF khi đọc để kiểm chứng RLS thực. Audit vi phạm check constraint sau khi EF đã gửi UPDATE trong transaction. Connection mới xác nhận rollback cả mutation và audit. Hai connection độc lập đọc cùng original revision, lần lưu stale bị chặn và không để lại audit thua. Case khác kiểm tra chặn audit ghi sang project khác và ghi publication marker qua context hẹp.

## Style và architecture

[.editorconfig](../../src/ControlPlane/.editorconfig) giới hạn override C# ở Control Plane. [ArchitectureTests](../../src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests) dùng Roslyn F01–F14 với case âm/dương, bao gồm semantic checks cho EF raw SQL và Npgsql trong Features. Reference sample dùng storage types thật, chỉ tồn tại dưới dạng source test. F12 là cảnh báo review. Suite đọc các file source thật trong Control Plane và các file P1 liên quan ở shared Data/Persistence tests. Generated source và build output được loại theo marker hoặc tên migration-generated trong thư mục Migrations.

[StyleBaseline.txt](../../src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests/StyleBaseline.txt) giữ debt theo file, rule và dấu nhận diện của dòng vi phạm. Test chỉ chấp nhận đúng số lần xuất hiện đã ghi cho từng mục, báo vị trí mới và cho phép giảm debt. Quy tắc F14 vẫn áp dụng với source Features hiện tại dù baseline có các lệnh SQL cũ. Kiểm tra architecture dùng NetArchTest cho dependency assembly, kiểm tra XML `ProjectReference` cho graph production và xác nhận platform migrator duy nhất nằm ngoài các plane. P1 không tạo module project hoặc chuyển route.

## Lệnh chạy lại

Từ root repository, dùng .NET SDK 10.0.405 theo `global.json` và quyền Docker. Fixture P1 được bật tường minh bằng `WION_TEST_CONTROL_P1=true`.

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore

for round in 1 2; do
  WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
    dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests \
    --no-build --no-restore --filter 'Phase=P1|FullyQualifiedName~ControlP0CharacterizationTests'
  WION_TEST_CONTROL_P1=true \
    dotnet test src/Persistence/tests/WionAgent.Persistence.IntegrationTests \
    --no-build --no-restore --filter Phase=P1
  dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests \
    --no-build --no-restore --filter Phase=P1
  bash src/ControlPlane/tests/run.sh \
    --filter 'FullyQualifiedName!~ControlP0CharacterizationTests&FullyQualifiedName!~ControlP1HttpTests'
  bash src/Persistence/tests/run.sh \
    --filter 'FullyQualifiedName~PlatformMigrationTests|FullyQualifiedName~ScopedPersistenceTests'
  dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore
  dotnet test src/ExecutionPlane/tests/WionAgent.Runtime.UnitTests --no-build --no-restore
done

dotnet format WionAgent.sln --verify-no-changes --no-restore --include \
  src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP1*.cs \
  src/Persistence/Persistence.PostgreSql/Configurations/ControlMappings.cs \
  src/Persistence/Persistence.PostgreSql/Reads/ControlReadDbContext.cs \
  src/Persistence/Persistence.PostgreSql/Writes/ControlWriteDbContext.cs \
  src/Persistence/tests/PlatformTestPostgres.cs \
  src/Persistence/tests/WionAgent.Persistence.IntegrationTests/P1*.cs

dotnet format WionAgent.sln --verify-no-changes --no-restore
```

## Kết quả và rollback

| Kiểm tra | Lượt 1 | Lượt 2 |
|---|---:|---:|
| P0 Testcontainers characterization | 3/3 | 3/3 |
| P1 HTTP, local auth/RLS scope và Respawn | 2/2 | 2/2 |
| P1 migration, mapping, RLS và rollback | 9/9 | 9/9 |
| P1 Roslyn, baseline và architecture | 50/50 | 50/50 |
| Hồi quy P0 Control Plane Compose | 19/19 + browser smoke | 19/19 + browser smoke |
| Hồi quy legacy migration/adoption và scoped PostgreSQL | 3/3 | 3/3 |
| Workflow unit | 91/91 | 91/91 |
| Runtime unit | 74/74 | 74/74 |
| Tổng xUnit | 251 pass / 0 fail / 0 skip | 251 pass / 0 fail / 0 skip |

- Locked restore và build solution thành công, 0 lỗi và 7 cảnh báo `NU1903` cho YamlDotNet 16.3.0. Test project Persistence tham chiếu EF Relational 10.0.16 để kiểm tra design model của migrator trong cùng process. Production package pins giữ nguyên.
- Roslyn ghi nhận 1.810 diagnostics cũ thuộc allowlist 1.827 diagnostics, không có vi phạm mới. Cảnh báo F12 gồm `McpDiscovery` và lớp mapping tập trung `ControlMappings`. Các declaration/handler legacy được giữ để tránh đổi hành vi hoặc format hàng loạt.
- Format các file liệt kê trong lệnh `--include` qua. Format toàn solution exit 2 với 2.781 diagnostic lỗi ở code đã có, gồm 2.547 whitespace, 232 IDE0011 và 2 charset. Trong `ControlRows.cs`, 72 diagnostic nằm ở các declaration cũ, không có diagnostic giao với các dòng P1 thay đổi. Quy tắc braces áp dụng tại Control Plane làm IDE0011 hiện ra trên code legacy, nên số trên không so trực tiếp với tổng format của P0.
- Các suite chưa chạy gồm root E2E với OIDC thật, Temporal/worker process, Identity và real-provider. Kiểm tra P1 dùng PostgreSQL thật, local bearer, bootstrap profile và runtime reader. Legacy alias opt-in vẫn chỉ có kiểm kê ở P0.

Rollback P1 bằng cách gỡ project ArchitectureTests và entry trong solution, fixture/suite P1 ở Control Plane và Persistence, cấu hình style cục bộ, cùng các package/reference/lock chỉ dùng cho P1. Hoàn nguyên friend assembly của test, context ghi và phần chia sẻ/điều chỉnh mapping. Giữ fixture Testcontainers và báo cáo P0. P1 không tạo migration hoặc thay schema nên rollback code không đòi down migration hay thay đổi dữ liệu đã xuất bản.
