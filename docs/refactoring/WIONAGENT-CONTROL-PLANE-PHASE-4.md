# Control Plane P4 — Resources

P4 chuyển **24 operation** theo [inventory P0](WIONAGENT-CONTROL-PLANE-PHASE-0.md) và
[báo cáo P3](WIONAGENT-CONTROL-PLANE-PHASE-3.md). Hai bản OpenAPI từ host P3 và P4 bằng nhau sau
khi parse JSON, với 95 path, 115 operation và 110 schema. Chính sách HTTP, phạm vi alias, schema ID
và payload giữ theo P3.

| Nhóm | Route chuyển sang Resources |
|---|---|
| Model | `GET` và `POST /v1/platform/model-versions/`, `GET P/models` |
| Provider | `GET O/model-providers/`, `PUT O/model-providers/{provider}`, `GET` và `PUT P/governance/credentials/openai` tiếp tục trả 410 |
| HTTP connection | `GET` và `POST P/connections`, `POST P/connections/import-yaml`, `POST P/connections/{id}/operations/publish`, `PUT P/connections/{id}/credential`, `PUT P/connections/{id}/state` |
| MCP | `GET` và `POST P/mcp/servers`, `GET P/mcp/connections`, `PUT P/mcp/connections/{id}`, `GET` và `POST P/mcp/tools`, `POST P/mcp/connections/{id}/discover`, `POST P/mcp/connections/{id}/sync-tool`, `POST P/mcp/oauth/begin`, `POST P/mcp/oauth/complete` |
| Knowledge | `GET P/deployments/{id}/knowledge`, gồm alias local đã có |

`O` là `/v1/organizations/{org}`. `P` là `O/projects/{project}`. Toggle model platform, audit
platform, org/project entitlement, alias `/model-versions`, MCP tool permission và knowledge
revoke tiếp tục do các owner Governance hiện hành xử lý. Deployment và task publication vẫn dùng
writer hiện hành.

## Persistence, quyền live và credential

Resources dùng trực tiếp scoped `ResourcesDbContext` và `ControlReadDbContext` cho knowledge.
Context dùng Control-role pool của host và tận dụng mapping vật lý chuẩn. Những thay đổi có audit
commit cùng transaction, với revision gốc được EF theo dõi cho HTTP connection, MCP connection và
provider. HTTP publish kiểm toàn bộ batch operation trước khi lưu, đồng thời giữ khả năng replay
cùng dữ liệu và từ chối thay đổi bytes của version đã tồn tại. Scope, FK, unique constraints và
immutable triggers vẫn được PostgreSQL thực thi.

Adapter chuyển tiếp `IResourceAdministration` nối Resources với `DirectorySql.LockAdminAsync`
qua đúng connection và transaction của EF. Nó giữ thứ tự directory lock, project-policy lock,
sau đó là thao tác theo scope. Đăng ký model mới lấy lock theo exact version như trước. Có thể
thay adapter khi Governance cung cấp điểm kiểm quyền trong transaction tương ứng. Read
`/models` truy vấn live cả platform, org, project và provider flags. Model bị revoke tiếp tục có
metadata với `enabled=false` theo hợp đồng cũ và bị loại khỏi tập version hiệu lực.

Credential tiếp tục dùng vault, binding data và storage hiện hành. Read DTO chỉ chiếu metadata
được phép. HTTP credential chỉ gắn với connection version chính xác. OAuth consume state commit
trước khi gọi token endpoint, sau đó lưu credential theo CAS sau khi kiểm lại quyền. MCP discover
kiểm quyền và revision trước egress và trước trả kết quả. Runtime vẫn thực hiện các kiểm tra được
pin và quyền sử dụng live theo các primitive hiện có.

## Query count

So sánh câu truy vấn nghiệp vụ của source P0 với EF command interceptor ở P4. Bỏ qua middleware
membership, kiểm tra active project và bind scope vì các bước này dùng cùng luồng ở hai bản.

| Read | P0 | P4 đo trên PostgreSQL |
|---|---:|---:|
| Platform model catalog | 1 | 1 |
| Effective models | 2 | 2 |
| Organization provider metadata | 1 | 1 |
| HTTP connection metadata | 1 | 1 |
| MCP server, connection và tool metadata | 1 mỗi route | 1 mỗi route |
| Knowledge metadata | 1 | 1 |

MCP tool metadata chiếu quyền bằng left join. HTTP publication lấy các operation ứng viên trong
một query giới hạn theo tập name/version/ID của request, rồi EF lưu theo quan hệ. Việc đọc
operation hiện có không phát sinh một query cho mỗi operation.

## Ngoại lệ SQL

| Owner | Lý do và kiểm chứng |
|---|---|
| Shared Data, binding RLS | `set_config` tham số hóa của P3 gắn scope vào physical connection. Test binding liên project và các regression pooling dùng đúng role non-owner. |
| Governance và runtime primitives | Directory row lock, project advisory lock và model advisory lock giữ nguyên primitive và transaction. EF không có API provider tương đương cho các lock này. Model revoke, HTTP disable và hồi quy permission xác nhận cùng policy. |
| Shared Data, MCP OAuth consume | `DELETE ... RETURNING` lấy ciphertext và exact revision của chính row vừa consume. `ExecuteDeleteAsync` trả số row. Ca OAuth dùng transport giả lập kiểm tra state đã biến mất trước RPC và lần replay trả 409. Cleanup cũ dùng EF `ExecuteDeleteAsync`. |
| Shared Data, đồng hồ PostgreSQL | Scalar `clock_timestamp()` giữ đồng hồ DB khi sửa provider và tạo expiry OAuth. Điều kiện hạn dùng trong LINQ ánh xạ `statement_timestamp()`. Ca OAuth kiểm tra state hoạt động và chỉ dùng một lần. |
| Runtime MCP refresh | Tiếp tục gọi `McpRefreshStore` để giữ claim/release và rotation CAS theo revision và generation. Runtime owner giữ SQL của refresh. Discovery ngoài transaction và reuse cùng pool có scope. |

MCP JSON và bản mô tả model lưu dạng text. LINQ sử dụng DbFunction PostgreSQL để đọc metadata
và kiểm tra trùng business key mà vẫn giữ nguyên bytes lịch sử.

## Rollback

Rollback bằng binary P3 hoặc khôi phục map và adapter cũ theo nhóm route. Giữ nguyên row
immutable, revision, audit, quyền live và ciphertext đã ghi. Schema, migration history và
vault key ID tương thích P3. Việc rollback chỉ đổi binary hoặc routing.

## Kiểm thử

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore
WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
  dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore \
  --filter 'Phase=P1|Phase=P2|Phase=P3|Phase=P4|FullyQualifiedName~ControlP0CharacterizationTests'
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.Definitions.UnitTests --no-build --no-restore
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore
WION_TEST_CONTROL_P1=true dotnet test src/Persistence/tests/WionAgent.Persistence.IntegrationTests \
  --no-build --no-restore --filter 'Phase=P1|Phase=P4'
bash src/Persistence/tests/run.sh \
  --filter 'FullyQualifiedName~PlatformMigrationTests|FullyQualifiedName~ScopedPersistenceTests'
bash src/ControlPlane/tests/run.sh \
  --filter 'FullyQualifiedName!~ControlP0CharacterizationTests&FullyQualifiedName!~ControlP1HttpTests&FullyQualifiedName!~ControlP2&FullyQualifiedName!~ControlP3&FullyQualifiedName!~ControlP4'
dotnet format WionAgent.sln --verify-no-changes --no-restore
```

Canary test kiểm tra response HTTP, audit qua API và database, log thu từ host, manifest qua API
và bản canonical trong PostgreSQL. Ca test khác kiểm tra exact pin, cross-project binding, revoke,
rollback batch HTTP và OAuth consume. OAuth transport giả lập, còn migration, EF query, RLS, CAS,
transaction và audit chạy trên PostgreSQL thật. Lượt này tập trung Control Plane và PostgreSQL.

| Kiểm tra | Kết quả |
|---|---|
| Locked restore và build | Pass, 0 lỗi. Build báo 10 cảnh báo NU1903 từ phiên bản YamlDotNet 16.3.0 đang pin. |
| P0–P4 PostgreSQL Testcontainers | 30 pass, 0 fail, 0 skip. Gồm 22 ca P0–P3 và 8 ca P4. |
| Architecture và Roslyn style | 61 pass, 0 fail, 0 skip. |
| Definitions Domain và Workflow compiler unit | 10 và 91 pass, 0 fail, 0 skip. |
| Persistence P1/P4 | 10 pass, 0 fail, 0 skip. Gồm install, upgrade, repeat migration, scoped persistence và mapping parity Resources. |
| Legacy migration và scoped persistence Compose | 3 pass, 0 fail, 0 skip. |
| Control Plane Compose | 19 pass, 0 fail, 0 skip. Browser smoke pass qua sign-in, draft, publication, admission recovery và sign-out. |
| Format danh sách file P4 | Pass. |
| Format toàn solution | Exit 2 với 2.152 diagnostic có sẵn, giảm 557 so với P3. Đối chiếu theo file và message ghi nhận 0 diagnostic mới. |

Các lượt cuối có tổng cộng 224 ca xUnit pass. Root E2E với OIDC thật, Temporal worker và real
provider nằm ngoài lượt kiểm chứng P4.
