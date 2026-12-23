# Control Plane P3 — Definitions

P3 tiếp nối [báo cáo P2](WIONAGENT-CONTROL-PLANE-PHASE-2.md) và đối chiếu theo
[inventory P0](WIONAGENT-CONTROL-PLANE-PHASE-0.md). Các ca hợp đồng workflow, task, catalog và đọc
task version đã chạy trên binary P2 trước khi gỡ phần định tuyến cũ. OpenAPI thu được từ hai host
trùng nhau sau khi parse JSON, với 95 path, 115 operation và 110 schema.

| Nhóm Definitions trong inventory | Kết quả |
|---|---|
| Draft agent | `UpdateAgentDraft` xử lý create và edit theo `expectedRevision`. `GetAgentDraft` phục vụ route detail chung cho cả ba kind và giữ quyền đọc draft archived. |
| Draft workflow và task | `UpdateWorkflowDraft`, `SaveTaskDraft`, `ArchiveDraft` và `ListDrafts` dùng EF Core. List giữ bộ lọc cũ, offset/limit và tie-breaker theo ID. |
| Catalog và import | Bốn slice catalog SDK/examples, import workflow YAML và import task YAML đều chạy qua module Definitions. Schema ID, JSON, status, policy và phạm vi alias giữ theo P2. |
| Task version | Hai route list/version đọc projection EF có scope và permission revision. Chúng giữ cả declarative task và MCP curated. Task route tiếp tục chỉ có ở URL sở hữu org/project. |
| Deployment và Governance | Các route validate/publish, đọc `/catalog/versions` và task permission tiếp tục dùng owner cũ theo inventory. Publication writer, transaction, pin và runtime contract giữ theo P2. |

## Draft và nhất quán

Handler dùng trực tiếp DbContext scoped và tải row có tracking. Rich Domain kiểm tra kind,
revision, archive và giới hạn nội dung. Create khởi đầu revision 1. Một edit được chấp nhận luôn
tăng revision một lần, kể cả khi payload bằng nhau. EF dùng original revision đã đọc khi phát
lệnh UPDATE. Chỉ xung đột concurrency của chính draft và unique violation trên
`control.drafts.drafts_pkey` khi create được ánh xạ thành `revision_conflict`.

Draft và audit dùng cùng một `SaveChangesAsync`. Scope đến từ project đã bind, actor đến từ
subject đã xác thực. Hai context dùng pool Control-role hiện có, bind scope trên mỗi lần mở
connection qua cơ chế dùng chung của P2. Mapping viết chỉ đổi field biên tập, giữ version trong
definition JSON, publication markers và các byte JSON của bản ghi chỉ đọc. JSON draft mới dùng
đúng serializer options cũ.

P3 từ chối tham chiếu node đã khai báo nhưng bị treo khi lưu workflow. Các placeholder trống vẫn
có thể lưu. Compiler hiện có tiếp tục kiểm tra đầy đủ graph, dependency, pin và quyền khi
validate/publish. Sai graph ở bước lưu trả `definition_rejected` trước khi thay đổi row hoặc audit.

## SQL và rollback

| Owner | Ngoại lệ và kiểm chứng |
|---|---|
| Shared Data, `ControlWriteDbContext` | Dùng một câu `SELECT clock_timestamp()` qua EF cho edit/archive. Giá trị mặc định ở DB chỉ áp dụng khi insert. `UtcNow` của provider dùng thời gian bắt đầu transaction, nên giữ timestamp đồng hồ PostgreSQL bằng một scalar query cố định. Ca đọc lại và ca rollback audit xác minh timestamp. Ngoại lệ có thể bỏ khi shared Data có cách tương đương để lấy đồng hồ DB qua provider mà vẫn giữ contract. |
| Shared Data, scope | Dùng primitive `set_config` tham số hóa đã có để bind scope vào physical connection. Test pooling, cross-project và race trên hai backend ID kiểm chứng đường này. |
| Adapter kiểm tra definition hiện có | Agent tiếp tục kiểm tra capability, model entitlement và compiler probe. Task tiếp tục lấy shared project-policy lock và đối chiếu exact binding trước khi lưu. SQL và lock của các primitive này vẫn do owner cũ thực thi. |

Task-version list đã bỏ raw UNION query. LINQ dựng join, `Concat`, thứ tự và phân trang ở server.
Hai DbFunction của PostgreSQL đọc thuộc tính `Reference` từ nội dung MCP định dạng text trong
projection. Test đọc cả kind, permission revision và cách ly project trên PostgreSQL.

Rollback theo nhóm bằng binary P2 hoặc hoàn nguyên đúng cặp route và registration của nhóm đó.
Nhóm draft trả quyền ghi về SQL CAS/audit cũ. Nhóm catalog/import/task-version trả lại bộ handler
P2. Revision, audit, JSON, published version và deployment đã commit đều đọc được bằng binary P2.
Schema và migration history giữ nguyên, vì vậy rollback chỉ cần đổi binary và route registration.

## Kiểm tra

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.Definitions.UnitTests --no-build --no-restore
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore
WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
  dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore \
  --filter 'Phase=P1|Phase=P2|Phase=P3|FullyQualifiedName~ControlP0CharacterizationTests'
WION_TEST_CONTROL_P1=true dotnet test src/Persistence/tests/WionAgent.Persistence.IntegrationTests \
  --no-build --no-restore --filter Phase=P1
bash src/Persistence/tests/run.sh \
  --filter 'FullyQualifiedName~PlatformMigrationTests|FullyQualifiedName~ScopedPersistenceTests'
bash src/ControlPlane/tests/run.sh \
  --filter 'FullyQualifiedName!~ControlP0CharacterizationTests&FullyQualifiedName!~ControlP1HttpTests&FullyQualifiedName!~ControlP2&FullyQualifiedName!~ControlP3'
dotnet format WionAgent.sln --verify-no-changes --no-restore
```

P3 dùng PostgreSQL 17.4 đã migrate và role ứng dụng non-owner. Race test mở hai HTTP request với
hai actor và hai scope DI. Interceptor chặn cả hai lệnh ghi trước khi gửi SQL, kiểm tra cùng
original revision cho edit và hai PostgreSQL backend ID khác nhau. Scope thứ ba xác nhận đúng một
revision và audit của actor thắng. Ca lỗi audit dùng constraint trigger deferred trong database
fixture riêng để hủy lúc commit, rồi đọc lại revision, timestamp, JSON và audit.

| Kiểm tra | Kết quả |
|---|---|
| Locked restore và build, SDK 10.0.405 | Pass, 0 lỗi. Build báo 9 cảnh báo NU1903 của dependency YamlDotNet 16.3.0 đang pin. |
| Control P0–P3 Testcontainers | 22 pass, 0 fail, 0 skip. Gồm 3 P0, 2 P1, 6 P2 và 11 P3. |
| Definitions Domain | 10 pass, 0 fail, 0 skip. |
| Architecture và Roslyn style | 60 pass, 0 fail, 0 skip. |
| Workflow compiler unit | 91 pass, 0 fail, 0 skip. |
| Persistence P1 | 9 pass, 0 fail, 0 skip. Gồm fresh migration, nâng cấp database có dữ liệu, migrate lần hai và mapping parity. |
| Legacy migration và scoped persistence Compose | 3 pass, 0 fail, 0 skip. |
| Control Plane Compose | 19 pass, 0 fail, 0 skip. Browser smoke pass qua sign-in, draft, publication, admission recovery và sign-out. |
| `dotnet format --verify-no-changes --no-restore --include` với danh sách file P3 | Pass. |
| Format toàn solution | Exit 2 với 2.709 diagnostic có sẵn, giảm 71 so với P2. Đối chiếu theo file và message ghi nhận 0 diagnostic mới. |

Các lượt cuối có tổng cộng 214 ca xUnit pass. Phạm vi kiểm chứng là Control Plane và PostgreSQL
disposable. Root E2E với OIDC thật, Temporal worker và real provider nằm ngoài lượt kiểm tra này.
