# Control Plane P6 — Deployment và publication

Checkout nền `e16549c`, .NET SDK `10.0.405`, PostgreSQL `17.4` trong Testcontainers. P6 chuyển 28 operation
sang Deployment. Các nhóm gồm validate/publish workflow trực tiếp và từ draft, validate/publish task,
published versions, deployments/revoke, runs/admission/cancel, approval, conversation consent, reconciliation
và project operations. OpenAPI chạy từ Control host và bản P5 trùng nhau sau khi parse JSON, với 95 path,
115 operation và 110 schema. Các route scoped và alias local tiếp tục dùng xác thực hiện có.

## Publication và khóa giao dịch

1. `IDefinitionSnapshotReader` của Definitions đọc draft bằng EF theo scope, loại và revision. Snapshot giữ
   body và marker publication hiện có. Đọc agent draft trước khi mượn connection cho transaction của
   Deployment để các request cạnh tranh dùng được chung pool. `WorkflowPlanCompiler` compile graph với các
   pin đã resolve từ catalog, task versions, agent drafts và MCP. Compiler và codec vẫn dùng chung với Execution.
2. Sau compile, publication lấy khóa chia sẻ trên organization row, cùng hàng mà Governance khóa độc quyền
   khi sửa membership, role hoặc service account. Kiểm lại quyền publish, revision của credential và thời hạn.
   Tiếp theo lấy khóa project-policy, khóa workflow draft để kiểm scope, revision, trạng thái archive và body,
   rồi khóa chia sẻ các agent draft theo thứ tự ID. Kiểm lại grant task/MCP và project settings. Chọn đúng model
   version theo request hoặc profile, kiểm quyền của từng model pin dưới advisory lock chia sẻ theo thứ tự ID.
   Task publish dùng khóa project-policy độc quyền hiện hành trước khi khóa task draft.
3. Deployment truyền chính connection và transaction đã giữ các khóa vào `DefinitionPublisher.PublishPreparedAsync`.
   Writer lưu capabilities, workflow, definition keys, deployment manifest, access và knowledge pins. Cùng transaction
   cập nhật marker của draft và ghi audit. Với service account, kiểm lại hạn dùng ngay trước commit. Thành công
   được trả sau commit. Retry draft cùng revision trả deployment đã commit. Publish trực tiếp giữ quy ước P5,
   cùng nội dung trả cùng deployment ID và mỗi request thành công có audit riêng.
4. `AdmitRunHandler` gọi `PostgresRunStore.AdmitDynamicAsync` của Execution. Admission ghi run, input đã mã hóa
   và start outbox `sequence_no=0` trong transaction riêng. Durable Dispatch xử lý Temporal sau commit.

## Bằng chứng PostgreSQL

| Ca | Kết quả được kiểm trên dữ liệu bền vững |
|---|---|
| Lỗi khi insert deployment access | Lỗi xảy ra sau khi writer đã stage immutable versions, keys và manifest. Connection độc lập thấy trạng thái trước publish. Bỏ fault rồi retry thành công. |
| Lỗi deferred tại commit publication | Trigger đối chiếu cùng transaction ID (`xmin`) của immutable versions, keys, manifest, deployment access, knowledge access, draft marker và audit. Sequence riêng ghi nhận trigger đã thấy đủ các ghi trước khi phát lỗi. Connection mới thấy toàn bộ ghi đã rollback và 0 start outbox. |
| Hai request publish cùng revision | PostgreSQL xác nhận cả hai đã compile và đang đợi khóa. Hai request nhận cùng deployment ID, database có một release, một audit và 0 start outbox. |
| Draft đổi revision trong lúc publish | Writer cũ nhận 409 sau khi lấy khóa, revision mới tồn tại, 0 ghi publication mới. |
| Publisher bị thu hồi hoặc platform model bị tắt | Phép revoke thắng trước khóa tương ứng. Publish nhận 403 khi mất quyền actor và 422 khi exact model mất entitlement. Không có ghi publication mới. |
| Runtime độc lập | Sau khi dispose Control host, `PublishedCatalog` dùng connection `wion_runtime` đọc deployment do writer trước cutover tạo và deployment P6. Kiểm tra `dag-v5`, workflow/version, node capability pin, model/price/policy pins, canonical bytes và digest sau khi đã sửa draft và tạo model version mới. |
| Digest sai | Insert bản ghi hỏng trong database fixture riêng với schema thật. Runtime trả `published_pin_invalid`, bản hợp lệ vẫn đọc được. |
| Admission và outbox | Hai request cùng run ID ghi một run, một input và một start command `sequence_no=0`, cùng `xmin`. Fault tại insert start để lại 0 run, 0 input và 0 outbox. Publish đã commit vẫn tồn tại và retry admission thành công. |

## Persistence và quay lui

P6 giữ cùng schema, migration history, canonical serialization và runtime contract `dag-v5`. SQL ở Deployment
Infrastructure dùng khóa hàng/advisory lock, `ON CONFLICT` và conditional update theo scope. Các lệnh này giữ
semantics PostgreSQL của publisher, cấp task permission, ghi draft marker và audit. EF phục vụ snapshot draft,
list/detail deployments, versions và run projections. Control và Execution tiếp tục dùng các pool và role đã có.

Quay lui bằng binary Control P5 trên cùng database. Immutable rows, access, audit và lịch sử Temporal đã commit
vẫn theo contract hiện hành. Ca tương thích đọc đồng thời artifact từ writer baseline và artifact của P6 bằng
cùng runtime reader sau khi dừng Control host.

## Lệnh kiểm chứng

```bash
dotnet restore WionAgent.sln --locked-mode -m:1
dotnet build WionAgent.sln --no-restore -m:1
WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
  dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore \
  --filter 'Phase=P1|Phase=P2|Phase=P3|Phase=P4|Phase=P5|Phase=P6|FullyQualifiedName~ControlP0CharacterizationTests'
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.Definitions.UnitTests --no-build --no-restore
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore
WION_TEST_CONTROL_P1=true dotnet test src/Persistence/tests/WionAgent.Persistence.IntegrationTests \
  --no-build --no-restore --filter 'Phase=P1|Phase=P4'
bash src/Persistence/tests/run.sh --filter 'FullyQualifiedName~PlatformMigrationTests|FullyQualifiedName~ScopedPersistenceTests'
bash src/ControlPlane/tests/run.sh \
  --filter 'FullyQualifiedName!~ControlP0CharacterizationTests&FullyQualifiedName!~ControlP1HttpTests&FullyQualifiedName!~ControlP2&FullyQualifiedName!~ControlP3&FullyQualifiedName!~ControlP4&FullyQualifiedName!~ControlP5&FullyQualifiedName!~ControlP6'
bash src/ExecutionPlane/tests/run.sh
bash tests/run-e2e.sh
dotnet format WionAgent.sln --verify-no-changes --no-restore
```

| Kiểm tra | Kết quả |
|---|---|
| Locked restore và build | Pass, 0 lỗi. 10 cảnh báo NU1903 hiện có cho YamlDotNet 16.3.0. |
| P0–P6 | 46 pass, 0 fail, 0 skip, gồm 10 ca P6. |
| Architecture và Roslyn style | 63 pass, 0 fail, 0 skip. |
| Definitions Domain và Workflow compiler | 10 và 91 pass, 0 fail, 0 skip. |
| Persistence | 10 ca Testcontainers và 3 ca migration/scoped Compose pass. |
| Control HTTP và browser Compose | 19 pass, 0 fail, 0 skip. Browser smoke pass. |
| Execution regression | 74 unit và 89 integration pass, 0 fail, 0 skip. Suite integration dùng PostgreSQL, Temporal và các worker thật với model mock. |
| E2E mặc định | 3 kiểm tra smoke pass với OIDC thật, gồm dispatcher outage/recovery, approval/cancel và phân loại token. |
| Format | File C# P6 pass. Toàn solution exit 2 với 1.543 diagnostic hiện có. So sánh theo file và nội dung với P5 ghi nhận 0 diagnostic mới. |
