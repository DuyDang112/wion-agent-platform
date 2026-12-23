# Kiến trúc Control Plane

Control Plane là một modular monolith cho quản trị tenant và vòng đời workflow.
`ControlPlane.Host` phục vụ HTTP API v1. Bốn module tổ chức theo vertical slice
và chia sẻ PostgreSQL với Execution Plane. Identity phát hành token người
dùng qua OpenIddict và quản lý database riêng. Angular Console dùng HTTP API
qua gateway.

```mermaid
flowchart LR
    Browser["Angular Control Console"] --> Gateway["Console gateway"]
    Gateway -->|"OIDC và session"| Identity["Identity API"]
    Gateway -->|"HTTP /v1"| Host["ControlPlane.Host"]
    Host -.->|"Discovery và introspection khi cấu hình"| Identity

    subgraph Control["Bốn module Control Plane"]
        Definitions
        Resources
        Governance
        Deployment
    end

    Host --> Definitions
    Host --> Resources
    Host --> Governance
    Host --> Deployment
    Definitions --> PlatformDb[("Platform PostgreSQL")]
    Resources --> PlatformDb
    Governance --> PlatformDb
    Deployment -->|"Manifest, access và audit"| PlatformDb
    Deployment -->|"Admission và operations"| Stores["Execution stores"]
    Stores -->|"Run, input và outbox"| PlatformDb

    Migration["Database.Migrations"] -->|"Schema và history"| PlatformDb
    Provisioning["Platform.Provisioning"] -->|"Tenant và worker metadata"| PlatformDb
    Identity --> IdentityDb[("Identity PostgreSQL database")]
    PlatformDb -->|"Lệnh đã commit"| Dispatch["Durable Dispatch Worker"]
    Dispatch --> Temporal
    Temporal --> Workers["Task và Agent Workers"]
    Workers -->|"Đọc pins và ghi durable state"| PlatformDb
```

## Module và dependency

| Module | Sở hữu | Use case tiêu biểu |
|---|---|---|
| **Definitions** | Draft workflow, agent, task và nội dung khai báo. Catalog authoring và projection task versions. | List/get draft, save/archive theo revision, import YAML, đọc SDK/example catalog. |
| **Resources** | Catalog metadata model/price, credential cấp org, HTTP connection/operation, MCP registry/OAuth và knowledge metadata. | Đăng ký exact model version, xoay credential, publish connection version, discover/sync MCP. |
| **Governance** | Directory, membership, role, service account, settings, cấp quyền, trạng thái truy cập và hạn mức. | Quản trị org/project, cấp model/task/MCP grant, đổi trạng thái connection, revoke knowledge, cập nhật cap, đọc audit/FinOps. |
| **Deployment** | Validate, publication và release. HTTP adapter cho run, approval, consent và reconciliation. | Resolve pins, compile `dag-v5`, publish workflow/task, revoke deployment, admit/cancel run và ghi quyết định qua Execution store. |

Mỗi module có ba project. **Domain** bảo vệ invariant bằng kiểu thuần.
**Features** chứa endpoint, handler, DTO và validator theo use case.
**Infrastructure** chứa adapter, transaction và query cần SQL. Features
tham chiếu Domain và Infrastructure của chính module. Các module gọi hợp
đồng hẹp trong [ControlPlane.Contracts](ControlPlane.Contracts). Ví dụ,
Deployment lấy draft snapshot và catalog qua `IDefinitionSnapshotReader`
và `IDefinitionCatalog`. Definitions gọi `IDraftDefinitionChecks` để dùng
logic kiểm tra khai báo tại Deployment.

[Host](ControlPlane.Host/README.md) gọi bốn điểm đăng ký module và tạo route
groups. `AddVerticalSlices` scan endpoint stateless, handler và validator.
Handler và validator được resolve theo scope request. Host xử lý policy
HTTP, xác thực và ánh xạ lỗi. Governance Infrastructure đọc membership,
project active và service account. Resources Infrastructure giữ primitive
khóa quyền quản trị của tài nguyên. Shared PostgreSQL infrastructure giữ
model EF, pool theo role và scope trên connection.

## Identity, scope và quyền

Ký hiệu `O = /v1/organizations/{org}` và
`P = /v1/organizations/{org}/projects/{project}`. Platform operations dùng
route `/v1/platform/…`. Console đọc danh sách org/project theo subject đã
xác thực. Route tenant lấy scope từ URL và quyền live trong PostgreSQL.

1. Host xác thực bearer. Root Compose dùng human access token OpenIddict
   với issuer, audience và scope đã cấu hình. Stack Control độc lập dùng
   local role token. Service account credential đi qua scheme riêng.
2. Middleware lấy subject đã xác minh, đọc membership và custom role theo
   route, rồi bind project scope một lần cho request. Service account chỉ
   khớp đúng project của credential và role hiện hành.
3. Policy yêu cầu quyền của operation. Route project kiểm active trước khi
   gọi endpoint. Command nhạy cảm kiểm lại quyền trong transaction theo
   invariant của use case.
4. Connection checkout bind `wion.org` và `wion.project`. Query có scope
   rõ ràng và PostgreSQL áp Row-Level Security (RLS). Pool reset khi trả
   connection.

| Vai trò | Phạm vi và quyền |
|---|---|
| **Platform admin** | Tạo organization, đăng ký/bật/tắt model version và đọc platform audit. Tenant route yêu cầu membership phù hợp. |
| **Org admin** | Quản trị org và các project thuộc org, thành viên org, provider credential, model grant cấp org và org budget. Có quyền admin/edit/publish/operate ở các project trong org. |
| **Org member** | Có visibility theo directory. Vào project cần project membership hoặc custom grant tương ứng. |
| **Project admin** | Quản trị chính project, gồm settings, thành viên, role, service account, project grant và project cap. Có cả bốn quyền nghiệp vụ. |
| **Reader** | `read`: draft, catalog, deployment và run metadata theo scope. |
| **Editor** | `read` + `edit`: lưu hoặc archive draft, import và validate. |
| **Publisher** | `read` + `publish`: publish revision và revoke deployment/knowledge access. |
| **Operator** | `read` + `operate`: admit, cancel, duyệt, đọc accepted output, quản lý consent và đối soát. |
| **Human custom role** | Tập quyền được cấp tường minh từ `read`, `edit`, `publish`, `operate` trong đúng project. |
| **Service account** | Một custom role trong đúng project. Kiểm expiry, revision, trạng thái và quyền live. Chỉ thực hiện nghiệp vụ được cấp, còn quản trị và Console access thuộc human identity. |

`wion_control` và `wion_runtime` là PostgreSQL roles của workload. Chúng
tách biệt với human/service account và worker pool credentials. Control dùng
`wion_control` cho dữ liệu module, `wion_runtime` cho lời gọi store
Execution theo operator scope, và key vault riêng cho provider credential.
Deployment job dùng owner credential trong bước provision.

## Từ draft đến workflow đang chạy

```mermaid
sequenceDiagram
    participant Client as Console hoặc SDK
    participant Def as Definitions
    participant Dep as Deployment
    participant DB as Platform PostgreSQL
    participant Dispatch as Durable Dispatch Worker
    participant Temporal
    participant Worker as Execution Worker

    Client->>Def: Save draft với expectedRevision
    Def->>DB: Commit revision và audit
    Client->>Dep: Validate hoặc publish revision đã chọn
    Dep->>Def: Đọc snapshot và exact agent draft pins
    Dep->>DB: Resolve dependency, kiểm lại quyền và version
    opt Publish
        Dep->>DB: Commit versions, manifest, access, draft marker và audit
        Dep-->>Client: deploymentId
    end
    Client->>Dep: Admit deployment với runId
    Dep->>DB: Execution store commit run, input mã hóa và start outbox
    Dep-->>Client: 202 và URL trạng thái theo project
    Dispatch->>DB: Claim lệnh start đã commit
    Dispatch->>Temporal: Start theo danh tính workflow ổn định
    Temporal->>Worker: Thực thi activity
    Worker->>DB: Đọc manifest đã pin và ghi kết quả bền vững
    Client->>Dep: Đọc run projection hoặc accepted output
```

- **Draft.** Save, edit và archive dùng CAS theo revision. Caller chọn rõ
  revision của agent draft và exact task version. Domain kiểm invariant, shared
  compiler kiểm graph, binding và dependency.
- **Publish.** Sau khi chuẩn bị plan, Deployment khóa và kiểm lại quyền
  publisher, project-policy, draft revision và dependency theo thứ tự của
  use case. Writer giữ một transaction PostgreSQL cho immutable versions,
  digest, manifest, access, marker và audit. Validate trả preview mà không
  ghi release. Replay draft revision đã commit trả lại deployment đã tạo.
- **Admission và operations.** Execution store kiểm scoped operator
  authority, deployment access, input, policy và budget. Run, encrypted
  input và start outbox commit nguyên tử. Cùng run ID và fingerprint trả
  lại admission cũ. Cancel và approval dùng command ID ổn định. HTTP
  `202`/command ACK xác nhận trạng thái đã commit. Kết quả cuối được đọc
  từ durable projection.
- **Runtime.** Dispatcher giao command sau commit. Worker đọc đúng manifest
  từ PostgreSQL khi Control host đã tắt. Temporal interpreter giữ tính xác
  định. Activity và dispatcher sở hữu I/O, lease/fence, model/tool claims và
  receipt. Các quyền được kiểm live tại những boundary hiện hành.

## Tính nhất quán và vòng đời triển khai

- Queries dùng scoped no-tracking projection và giới hạn kết quả. Draft
  và các mutation đã chuyển dùng scoped EF. Primitive cần row/advisory lock,
  conditional upsert hoặc atomic receipt dùng SQL tham số hóa. Trên đường
  ghi, audit đi cùng mutation trong transaction của owner. Discovery và
  OAuth thực hiện RPC ngoài transaction. OAuth consume state trước exchange
  và ghi credential bằng CAS sau khi kiểm lại quyền.
- Model version và rate card bất biến. Quyền dùng cần catalog enabled,
  org grant, project grant và provider policy đang cho phép. Quyền thu hồi
  có hiệu lực ở lần kiểm fresh, còn lịch sử release và receipt giữ nguyên
  pins. Governance đặt cap. Execution giữ reserve, settle và ledger theo
  tháng claim UTC.
- `Database.Migrations` sở hữu platform schema và history.
  `Platform.Provisioning` chạy sau migration để cấp seed tenant và worker
  metadata. Host và workers kiểm compatibility lúc startup.
  `/readyz` kiểm schema qua cả hai datasource của host. Root Compose
  còn kiểm OIDC discovery qua backchannel đã cấu hình.
- Suite Control-only xác minh contract HTTP, role/scope và các trạng thái
  bền vững đến outbox. Testcontainers phủ race, rollback và manifest đọc
  độc lập. Root Compose E2E xác minh OIDC, dispatcher, Temporal và accepted
  output với model mock. [Kiểm thử](Tests/README.md)

[Hướng dẫn chạy Control Plane](README.md) ·
[Runbook PostgreSQL](../../deploy/postgres/README.md) ·
[Kiến trúc Execution Plane](../ExecutionPlane/architecture.md)
