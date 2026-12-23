# Control Plane P7 — đối soát cutover và quay lui

Checkout nền `e16549ced849e5c7fcef625b25d2c847445ae1c2` cùng working tree P0–P6.
P7 dùng .NET SDK 10.0.405, PostgreSQL `postgres:17.4`, Temporal `temporalio/server:1.32.0`
và Docker Compose 5.8.1. Tất cả lượt chạy dùng DB fixture hoặc stack Compose riêng.

**P7 đạt các gate theo phạm vi kiểm tra mục 9.** Format toàn solution còn các diagnostic
baseline được ghi bên dưới. Bản nghiệm thu dùng mock model và hạ tầng kiểm thử.

## Route, ownership và contracts

[Ca đối soát route](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP7RouteTests.cs)
đọc từng dòng trong [ma trận P0](WIONAGENT-CONTROL-PLANE-PHASE-0.md) và ghép verb, template với metadata
của host thật. Phép so route chuẩn hóa slash cuối như routing ASP.NET. Test kiểm assembly
chứa handler, authorization metadata và HTTP 401 qua từng operation nghiệp vụ. Hai probe
`/healthz` và `/readyz` trả 200. Swagger chạy qua middleware. Metrics trả 404 khi tắt và
Prometheus text khi bật. Ca opt-in kiểm toàn bộ 40 alias local/dedicated và so từng operation
OpenAPI với route scoped tương ứng.

| Owner P7 | Số operation | Nhóm đối chiếu với P0 |
|---|---:|---|
| Definitions | 13 | Draft, import YAML, SDK/examples catalog, task-version reads |
| Resources | 24 | Platform/effective model metadata, provider credential, HTTP connection, MCP registry/discovery/OAuth, knowledge listing |
| Governance | 48 | Directory, membership, console access, audit, policy, role/service account, grants, budgets và ledger projection |
| Deployment | 28 | Compile/preview, publication, release, run, approval, consent, reconciliation và operations |

Host có 113 operation nghiệp vụ, 2 operation health và 40 alias khi opt-in. Số route trùng
là 0. OpenAPI scoped của P7 và binary P6 bằng nhau sau khi parse JSON. Bản capture trước P2
và bản P6 cũng bằng nhau. Chuỗi đối chiếu có 95 path, 115 operation và 110 schema, gồm
metadata response, phương thức xác thực, schema ID và operation ID nếu có. Hồi quy HTTP xác
minh các status và error code đã được đặc tả, gồm scope 403/404, stale revision 409, retired
credential 410, validation 422 và admission 202. Ma trận P0 vẫn chỉ ra các nhánh payload hoặc
lỗi riêng chưa có test trực tiếp. Bài đối soát route kiểm tra metadata, auth mặc định và
OpenAPI của từng verb, còn các suite HTTP thực thi các kịch bản nghiệp vụ đã được phủ.

Bốn module có đủ 12 project Domain, Features và Infrastructure. Một API host gọi bốn
registration module. NetArchTest, kiểm tra project references và DI scan lặp xác nhận
ranh giới assembly, lifetime và danh sách endpoint. Definitions cung cấp
`IDefinitionCatalog` và `IDefinitionSnapshotReader` cho Deployment. Snapshot mang scope,
kind, revision, body và publication marker. `IDraftDefinitionChecks` là boundary từ
Definitions đến adapter compile của host. Resources nối kiểm tra admin qua
`IResourceAdministration` trên cùng connection/transaction. `IGovernanceRequestAccess`
nối verified actor/scope vào Governance. DTO dùng ID, definition, Result và dữ liệu thuần.
Deployment tiếp tục gọi store Execution cho admission và các lệnh vận hành.

P7 gỡ `ControlDatabase.Source`, đường tạo read context thủ công `ReadAsync`, writer
`AuditAsync`, global using tương ứng và năm phương thức không còn caller trong
`ApiResults`. Hai project reference trực tiếp của host đến Workflow.Serialization và
Business.OrderManagement được gỡ. Definitions vẫn dùng hai dependency qua graph module.
Đã rà DI/scanner, HTTP metadata và schema ID, SDK/catalog, bootstrap, worker và test
fixtures khi xét caller. Các registration route legacy trong host đã được gỡ qua P2–P6.
P7 giữ registration còn caller, gồm kiểm quyền runtime, scope/active project, MCP client,
vault, adapters kiểm quyền và compile, cùng alias local và endpoint 410 theo hợp đồng.

## Transaction và SQL giữ lại

| Owner commit hoặc read | Ràng buộc đối chiếu P0 và bằng chứng regression |
|---|---|
| Definitions | Create/update/archive draft dùng tracked EF, revision gốc và một lần SaveChanges cho mutation và audit. `UpdateWorkflowDraft` là command mẫu, `ListDrafts` là read EF no-tracking có scope, giới hạn và ID tie-breaker. Domain tests phủ kind/revision/archive và graph. P3 bổ sung từ chối tham chiếu treo ở bước lưu. Race riêng có một writer và một audit thắng. Fault ở commit giữ nguyên draft. |
| Resources | HTTP version, MCP và provider mutation commit cùng audit, với exact pins, CAS và vault riêng. RPC discovery/OAuth ngoài transaction. OAuth consume state trước exchange, rồi CAS credential sau khi kiểm lại quyền. P4 phủ secret redaction, foreign binding, HTTP batch rollback, tool pin, quyền live và state chỉ dùng một lần. |
| Governance | Directory/admin lock trước mutation. Project-policy trước model lock khi cùng sử dụng. Provisioning ghi project, settings từ trigger, directory, assignment, budget/grants và audit cùng commit. Limit update giữ reserved/spent. Monthly cap khóa lifetime row trước monthly row. Execution vẫn quản lý reserve/settle/ledger và UTC month. P5 phủ grant/audit rollback, live revoke và cạnh tranh reservation. |
| Deployment | P6 thêm recheck quyền publisher và credential dưới organization gate. Publish khóa policy và draft/pins theo thứ tự đã kiểm chứng. Writer nhận cùng connection/transaction và commit immutable versions, manifest, access, knowledge, draft marker và audit. Revoke cập nhật access và audit cùng transaction. P6 phủ race draft/revoke/model, duplicate publish và deferred commit fault. |
| Execution qua Deployment | Admission giữ nguyên project-policy trước run lock, ghi run, input đã mã hóa và start outbox trong một transaction. Approval/cancel dùng command ID ổn định. Consent giữ nguyên accepted history. Reconciliation giữ fence, bằng chứng và kỳ UTC gốc, còn dispatcher gửi Temporal sau commit. Các ca P6, Execution và cross-plane kiểm trạng thái bền vững và send-once. |

| SQL còn chạy | Lý do giữ và nơi kiểm chứng |
|---|---|
| Host security và shared tenancy | `set_config` theo physical checkout, live directory/custom membership, revision/expiry và hash của service account, cùng kiểm active project. P1 pool reuse/RLS, HTTP directory và service account kiểm đúng authority và cách ly. |
| Shared DB clock và PostgreSQL functions | `clock_timestamp()` giữ timestamp DB cho draft, provider, OAuth và account. Các projection JSON text dùng DbFunction. Governance giữ `control.list_organizations`, `control.monthly_project_costs`, `control.has_custom_membership` và `execution.assign_worker_templates` vì quyền, phân trang và cấp assignment là primitive DB. P1/P3/P4/P5 và migration verifier phủ các đường này. |
| Governance và Resources Infrastructure/shared Data | Row/advisory locks giữ cùng transaction với CAS/audit. Immutable model entitlement seed dùng `ON CONFLICT DO NOTHING` và đối chiếu exact bytes. OAuth dùng `DELETE … RETURNING` để claim một lần. MCP refresh giữ revision/generation CAS trong runtime. Các ca revoke, replay, scope và commit fault chạy trên PostgreSQL. |
| Deployment Infrastructure và shared publication | Organization/draft row locks, permission lookup, task-version/permission upsert, marker CAS, conditional revoke và audit dùng cùng session. Shared writer giữ canonical bytes, digest, key uniqueness và pin. P6 kiểm race bằng hai connection, lỗi tại insert và lỗi deferred tại commit. |
| Shared Execution Infrastructure | Admission/outbox, approvals, lease/fence, dự trữ/claim/settle, reconciliation, receipts và operational projections giữ primitive có thẩm quyền. Execution PostgreSQL/Temporal và cross-plane kiểm các outcome durable, đồng thời xác nhận recovery và không gửi lại side effect đã claim. |

P7 gỡ đường SQL audit cũ ở host. Hai migration đã áp dụng, snapshot, managed schema contract,
RLS, grants, triggers và lịch sử Identity được giữ nguyên. Test fresh, repeat migrate và
managed verify chạy bằng migrator thật. Test populated upgrade cài đúng baseline EF, seed
draft, immutable deployment, run đang chạy, start outbox đã ACK, model claim, ledger reserve
và monthly rollup. Sau migrate, test so snapshot rows gồm ID, byte/digest, trạng thái và số
dư, rồi đọc deployment và outbox bằng `wion_runtime`. Mapping parity chạy kiểm
`HasPendingModelChanges() == false`. Suite Compose riêng chạy legacy adoption/drift,
scoped persistence và UTC ledger rollover.

## Runtime độc lập và rollback

[Ca rollback](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP7CutoverTests.cs)
chạy P6 → P7 → P6 trên cùng DB PostgreSQL Testcontainers. P6 ghi một release. P7 đăng ký
model, cấp org/project grant, lưu draft, publish release và admit. Sau khi P7 dừng,
`PublishedCatalog` với role runtime và cache mới đọc cả hai release, kiểm `dag-v5` và digest.
Ca P6 riêng kiểm đầy đủ canonical bytes và exact capability/model/price/policy pins. P6 mở
lại bằng đúng key fixture và đọc OpenAPI, draft, deployment và run do P7 ghi. Admission lặp
trả 202 và giữ cùng ID start command cùng một input. Rehearsal PostgreSQL này dừng ở outbox.

Khi cần quay lui, dừng Control API hiện tại, khởi động bản P6 đã lưu cùng cấu hình và role,
rồi kiểm readiness, quyền, draft/deployment/run projections và quan sát outbox bằng
dispatcher đang phục vụ. Giữ nguyên key, revision, manifest, ledger, outbox và Temporal history.
Quay lui chỉ thay binary Control API. Lịch sử migration giữ nguyên. Với vấn đề runtime hay
topology, áp dụng quy trình drain riêng đã ghi trong runbook nền tảng.

## Kết quả kiểm thử

| Suite | Pass | Fail | Skip | Thời gian test |
|---|---:|---:|---:|---:|
| Control P0–P7, Testcontainers | 49 | 0 | 0 | 2m 41s |
| Control HTTP Compose | 19 | 0 | 0 | 5s |
| Control browser smoke | 1 | 0 | 0 | Trong runner Control Compose |
| NetArchTest, project graph và Roslyn F01–F14 | 63 | 0 | 0 | 5.42s |
| Definitions Domain | 10 | 0 | 0 | 0.11s |
| Workflow compiler | 91 | 0 | 0 | 0.41s |
| Persistence Testcontainers, fresh/upgrade/repeat, RLS và mapping | 10 | 0 | 0 | 37.27s |
| Persistence Compose, legacy/scoped | 3 | 0 | 0 | 11s |
| Runtime unit | 74 | 0 | 0 | 2s |
| Execution integration, PostgreSQL và Temporal | 89 | 0 | 0 | 3m 41s |
| Cross-plane xUnit, PostgreSQL và Temporal | 18 | 0 | 0 | 2m 19s |
| E2E mặc định, OIDC và Temporal | 5 | 0 | 0 | Compose tạm |
| E2E đổi binary P6 → P7 giữa một run, OIDC và Temporal | 5 | 0 | 0 | Compose tạm |

Tổng xUnit 426 pass. Lượt Roslyn đầu bắt ba vi phạm mới về cột và khoảng trắng. Đã sửa
và chạy lại, còn 216 findings được chấp nhận theo baseline, 0 findings mới. F12 báo hai
điểm review có sẵn. `ControlP4ConnectionTests` 215 dòng gom các ca cùng fixture connection,
còn `ControlMappings` 471 dòng tập trung mapping vật lý. Giữ hai class trong P7 để tránh đổi
cấu trúc ngoài phạm vi. Format file C# P7 pass. Format solution exit 2 với 1.541 diagnostic
có sẵn, giảm hai so với P6 và 0 diagnostic mới theo file và nội dung.
Locked restore/build pass, 0 lỗi và 10 cảnh báo NU1903 có sẵn cho YamlDotNet 16.3.0.

Query nghiệp vụ giữ số đo P0/P4 với các mẫu đại diện. Platform models, provider metadata,
HTTP connection, MCP server/connection/tool và knowledge dùng một query mỗi read.
Effective models dùng hai. P3 draft pagination có cùng scope, paging ổn định, và test đếm
bốn query qua các lần list liên tiếp. Đây là số query nghiệp vụ, tách phần binding và
authorization như các báo cáo P3–P4. Các test so payload trên cùng DB dùng role đã xác minh.

Phép đo replay GET draft trên cùng row PostgreSQL, cùng cấu hình và sau warm-up có 20 request
mỗi binary. Lượt P7 riêng ghi P6 p50/p95 **5,96/11,23 ms**, P7 **3,60/4,84 ms** và 0 lỗi
ở cả hai phía. Lượt chạy đồng thời nhiều suite ghi P6 **6,38/12,02 ms**, P7 **9,78/33,47 ms**
và cũng 0 lỗi. Đường GET và số query giữ theo baseline. Hai mẫu chạy tuần tự trong cùng
fixture cho thấy độ nhiễu của môi trường và chưa đủ để suy ra mức tăng hay giảm latency.

### Coverage Temporal

[E2E bốn module](../../tests/smoke/test_full_stack.py) dùng token người thật do OpenIddict
cấp trong stack. Luồng đăng ký exact model/price (Resources), cấp org/project grant
(Governance), lưu draft (Definitions), validate/publish và admit (Deployment) chạy đến
accepted artifact của Execution với model mock. Sau dispatcher outage, start outbox chuyển
từ pending sang sent, có đúng một Temporal execution và một encrypted input. History xác
nhận workflow type và queue cùng task/agent activity IDs.

Ở lượt đổi binary, Compose chạy P6 trên đúng stack đó bằng mount chỉ đọc và P6 admit
workflow chờ approval. Dừng Control API, đọc trạng thái PostgreSQL và history Temporal
khi API tắt, rồi restart Task Worker. Compose thay riêng Control API bằng P7. Approval
Update hoàn thành trên cùng Temporal run ID và history, một nhánh join được schedule một lần
và không sinh execution thứ hai. Ca cancel xác nhận native cancel event và từ chối output
sau cancel. Execution và cross-plane bao gồm recovery sau worker kill, dispatch competition,
replay admission/decision, revocation, unknown receipts và reconciliation. Phạm vi Temporal
là workflow `dag-v5` của fixture và queue contract hiện hành. Replay history của engine cũ,
provider thật, HA, tải production và triển khai thật nằm ngoài bằng chứng P7.

### Lệnh chạy lại

```bash
dotnet restore WionAgent.sln --locked-mode -m:1
dotnet build WionAgent.sln --no-restore -m:1
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.Definitions.UnitTests --no-build --no-restore
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore

# Chọn DLL từ thư mục build/publish P6 đã lưu trước khi build P7.
export WION_TEST_CONTROL_PREVIOUS_BINARY=/tmp/wion-p7/p6-api/WionAgent.ControlPlane.Api.dll
WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
  dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore \
  --filter 'Phase=P1|Phase=P2|Phase=P3|Phase=P4|Phase=P5|Phase=P6|Phase=P7|FullyQualifiedName~ControlP0CharacterizationTests'
WION_TEST_CONTROL_P1=true dotnet test src/Persistence/tests/WionAgent.Persistence.IntegrationTests \
  --no-build --no-restore --filter 'Phase=P1|Phase=P4'
bash src/Persistence/tests/run.sh \
  --filter 'FullyQualifiedName~PlatformMigrationTests|FullyQualifiedName~ScopedPersistenceTests'
bash src/ControlPlane/tests/run.sh \
  --filter 'FullyQualifiedName!~ControlP0CharacterizationTests&FullyQualifiedName!~ControlP1HttpTests&FullyQualifiedName!~ControlP2&FullyQualifiedName!~ControlP3&FullyQualifiedName!~ControlP4&FullyQualifiedName!~ControlP5&FullyQualifiedName!~ControlP6&FullyQualifiedName!~ControlP7'
bash src/ExecutionPlane/tests/run.sh
bash tests/run-cross-plane-regressions.sh
env -u WION_TEST_CONTROL_PREVIOUS_BINARY bash tests/run-e2e.sh
bash tests/run-e2e.sh

dotnet format WionAgent.sln --verify-no-changes --no-restore --include \
  src/ControlPlane/ControlPlane.Api/ControlPlaneRegistration.cs \
  src/ControlPlane/ControlPlane.Api/Infrastructure/Persistence/ControlDatabase.cs \
  src/ControlPlane/ControlPlane.Api/Infrastructure/Http/ApiResults.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/P0PostgresFixture.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP7RouteTests.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP7CutoverTests.cs \
  src/Persistence/tests/WionAgent.Persistence.IntegrationTests/P1MigrationTests.cs
dotnet format WionAgent.sln --verify-no-changes --no-restore
```

VSTest cần socket loopback. Docker cần quyền truy cập daemon. Các runner provision, migrate
và dọn fixture riêng. Log cục bộ ở `/tmp/wion-p7`. Bảng trên trích số liệu mà không đính
kèm token, thông tin kết nối, raw provider body hoặc nội dung artifact.
