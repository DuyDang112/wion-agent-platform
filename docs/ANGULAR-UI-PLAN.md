# Kế hoạch Angular cho WionAgent Platform

**Rà soát theo mã nguồn ngày 2026-12-23.** Console đã có luồng đăng nhập → chọn workspace → soạn agent/workflow → validate → publish đúng revision → tạo run → xem receipts, accepted output và chi phí. Session tiếp theo nên bắt đầu ở **2A · Onboarding và thành viên** để quản trị viên tạo và cấp quyền cho workspace ngay trên Console. Sau 2B, có thể nghiệm thu từ tenant mới đến run mock mà không cần gọi API thủ công để cấp model grant.

Căn cứ rà soát gồm route và API adapter Angular, endpoint của bốn module Control Plane và browser harness. Kết quả smoke đã chạy được ghi theo từng đợt trong nhật ký FE. Đợt rà soát này cập nhật tài liệu theo mã nguồn. [Routes Angular](../src/ControlPlane.Web/src/app/app.routes.ts) · [Host và OpenAPI v1](../src/ControlPlane/ControlPlane.Host/README.md#http-contract) · [System manual](WIONAGENT.md#9-api-reference) · [Nhật ký FE](../src/ControlPlane.Web/IMPLEMENTATION-LOG.md)

## Phạm vi và quyền

| Phạm vi | Ai dùng và làm gì |
| --- | --- |
| Identity · `/identity/` | Identity admin quản lý người dùng, session và OAuth client trong app riêng. Tenant admin gán membership theo `subject` đã biết. |
| Platform · `/console/platform` | Platform admin tạo organization, đăng ký model/price version, đổi trạng thái catalog và xem catalog audit. Quyền vào tenant đến từ membership. |
| Organization · `/console/organizations/:org` | Thành viên xem danh bạ được cấp. Org admin tạo project, quản lý thành viên, credential provider, model grant, ngân sách và audit của org. |
| Project · `/console/organizations/:org/projects/:project` | `read` xem metadata và receipts. `edit` lưu/validate draft. `publish` xuất bản revision, revoke deployment và knowledge ACL theo quyền endpoint. `operate` admit/cancel run, quyết định approval, đọc accepted output và đối soát. Project admin hoặc org admin quản lý membership, settings, project grants và tích hợp. |
| Hạ tầng | Worker topology, queue, rollout, drain và replay thuộc quy trình triển khai. Project Operations xem snapshot giới hạn theo scope từ API. |

Console đã dùng `GET /v1/access`, `GET O/access` và `GET P/access` để hiển thị theo quyền hiện hành. Custom role kết hợp độc lập `read/edit/publish/operate`. Service account Control Plane thuộc đúng một project và có hạn dùng. OAuth machine client thuộc Identity, quản lý ở Identity Console. [Tenant authorization](WIONAGENT.md#4-tenant-identity-and-permissions) · [Access slices](../src/ControlPlane/Modules/Governance/Governance.Features/Features/Access) · [Identity Console](../src/IdentityPlane/Identity.Web/README.md)

## Bản đồ màn hình và API

Trong bảng, `O` là `/v1/organizations/{org}`, `P` là `O/projects/{project}`. Tên mục hiển thị bằng tiếng Anh theo Console hiện tại. Các mục trong cột khoảng trống là tên màn hình đề xuất.

| Khu vực | Hiện có trên Console | Khoảng trống và contract để triển khai | Phase |
| --- | --- | --- | --- |
| Session và Workspaces | Welcome, OIDC callback/logout, nhập token ở gateway standalone, danh bạ org/project, deep link và recheck quyền khi đang mở. | Mỗi route mới cần được mở lại đúng sau đăng nhập qua allowlist và xóa dữ liệu cũ khi đổi scope. | 0, xuyên suốt |
| Organization và Project | Trang org chỉ liệt kê project. Project Overview đọc settings, ngân sách tổng và run gần đây. | **Workspace provisioning**, **Organization Members**, **Project Members**. Tạo/đổi tên org và project, gán/thu hồi theo `subject` qua `/v1/organizations`, `O`, `O/projects`, `P` và `O/members` / `P/members`. Bổ sung lối tắt theo quyền và deployment gần đây trên Overview khi nối điều hướng. | 2A |
| Project Access và Settings | Đã có cờ quyền. Overview hiển thị policy tóm tắt. | **Roles**, **Role Bindings**, **Service Accounts** qua `P/governance/{roles,role-bindings,service-accounts}`. **Project Settings** qua `GET/PUT P/settings` cho pause/resume admission, provider flags, mutation policy và run limits. | 2A |
| Models và Providers | `/platform` liệt kê model version chỉ đọc. Workflow editor đọc `P/model-entitlements` cho danh sách gợi ý. | Mở rộng **Platform Models** với register model/price, enable/disable và audit. Thêm **Organization Providers** cho credential metadata, đặt/rotate/revoke và **Model Entitlements** ở org/project. Dùng `/v1/platform/model-versions`, `O/model-providers`, `O/model-entitlements`, `P/model-entitlements` và `P/models`. | 2B |
| FinOps và Audit | Project Overview có ngân sách tổng. Run Details có ledger phân trang. | **Organization Budget**, **Project FinOps**, **Organization Audit**, **Project Audit**. Dùng `O/budget`, `O/budget/monthly`, `O/budget/monthly/projects`, `P/finops/budget`, `P/finops/monthly`, `O/audit`, `P/audit`. Platform catalog audit đi cùng 2B. | 2C |
| Workflows và Agents | Danh sách draft phân trang, editor JSON, workflow example/import YAML, DAG chỉ đọc, save/archive, xử lý conflict, exact agent/model pins và validate/publish workflow revision. | **Catalog / Published Versions** qua `P/catalog/capabilities`, `P/catalog/workflows`, `P/catalog/versions[/{id}]`. Thêm form có kiểu cho các trường DSL thường dùng và picker có phân trang cho agent/model. Workflow vẫn là điểm publish các agent pin. | 5A |
| Deployments | Danh sách, manifest, form chạy và **Revoke Deployment** có xác nhận. **Knowledge Access** đọc metadata qua `GET P/deployments/{id}/knowledge` và cho publisher revoke theo exact document version. | Thư viện và ingestion Knowledge cần contract riêng. | 3A, 5B |
| Runs và Approvals | Danh sách phân trang với bộ lọc trạng thái và deployment toàn project, admission, polling, receipts, cancel, accepted output và run ledger. Run Details đọc gate qua `GET P/runs/{id}/approvals` và gửi quyết định qua `POST .../approvals/{node}/decision`. | Bộ lọc thời gian và approval inbox cần chốt read contract. | 3A, 6 |
| Operations và Reconciliation | Operations hiển thị số đếm giới hạn từ `P/operations`. | **Reconciliation** cho model holds và tool outcomes qua `P/reconciliation/{models,tools}` và `P/reconciliation/runs/{run}/{models,tools}/…`. Liên kết Operations → Reconciliation → Run Details/ledger. | 3B |
| HTTP Connections | Console có danh sách, import YAML, publish connection/operation, đổi state và rotate/revoke credential. | Dùng metadata phân trang từ `P/connections/{id}/versions` và `P/connections/{id}/versions/{version}/operations` để tìm lại exact pins sau reload và phục vụ picker của Tasks. | 4A |
| Declarative Tasks | Console liệt kê draft bằng `kind=task`, import/validate DSL, publish revision và đổi quyền trên exact version. Workflow editor lưu `taskVersions` theo ID và digest. | Dùng danh mục task version cho luồng MCP sau khi server và tool đã được curate ở 4C. | 4B |
| MCP | **MCP registry** quản lý server, connection, discovery, schema review, sync và grant theo version. Callback riêng nối `P/mcp/oauth/{begin,complete}` với tab project đã xác thực. | Canary external OAuth qua HTTPS theo route của operator. | 4C |
| Conversations và Consent | Operator mở, đọc metadata và revoke theo ID trong Deployment Detail. Admission gắn `conversationId` đã kiểm tra cho đúng deployment. | Danh sách conversation cần contract riêng. | 5B |

Khi triển khai, lấy payload, query, policy và error code từ endpoint/DTO hoặc OpenAPI của host. Route inventory test là điểm đối chiếu khi thêm endpoint. Các route credential OpenAI cấp project cũ và alias `P/model-versions` đã bị loại khỏi inventory. [Governance](../src/ControlPlane/Modules/Governance) · [Definitions](../src/ControlPlane/Modules/Definitions) · [Resources](../src/ControlPlane/Modules/Resources) · [Deployment](../src/ControlPlane/Modules/Deployment) · [Route inventory test](../src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests/Host/RouteInventoryTests.cs)

## Lộ trình triển khai

Phase 0 và 1 là baseline đã có. Phase 2–6 dưới đây là lộ trình UI. Mục “Phase 3 · Control Plane độc lập” trong nhật ký FE là mốc refactor backend, còn phase 3 ở đây dành cho vận hành Console.

| Phase | Phạm vi và phụ thuộc | Điều kiện nghiệm thu |
| --- | --- | --- |
| **0 · Nền tảng** · đã có | Build từ lockfile, session, gateway, workspace và scope. | Nhật ký đã ghi nhận browser smoke cho OIDC, deep link, đổi project, thu hồi membership/session và standalone login. |
| **1 · Authoring và run MVP** · đã có | Draft, exact pins, publish, deployment, admission, receipts, output và ledger. | Nhật ký đã ghi nhận smoke OIDC với mock model và smoke standalone tới trạng thái `accepted`. |
| **2A · Onboarding và thành viên** | Sau 1. Làm theo thứ tự directory + members → roles/service accounts → settings. | Tạo tenant theo đúng vai trò. Người dùng thấy đúng workspace sau khi được cấp quyền. Thu hồi membership có hiệu lực khi tab đang mở. Token service account chỉ hiện một lần. Pause chặn admission mới. |
| **2B · Catalog, credential và model grant** | Sau 2A. | Tenant mới được cấp quyền dùng mock trên cả ba lớp. Thực hiện publish và run từ UI. Tắt grant cha làm deny publish/admission mới, giữ cờ local của grant con. Credential chỉ đọc metadata. |
| **2C · FinOps và Audit** | Sau 2A, dùng tenant/run đã tạo ở 2B cho nghiệm thu. | Sửa đúng hạn mức và tháng UTC. CAS báo conflict khi hai admin cùng sửa. Org thấy phân bổ theo project. Project reader thấy dữ liệu đúng scope. Audit đối chiếu với lệnh đã commit. |
| **3A · Approval theo run và revoke deployment** | Dựa trên MVP. Có thể thực hiện song song với governance khi dùng workspace đã seed. | Quyết định gate đúng hạn, reload đọc được quyết định đã commit, giữ `commandId` cho cùng thao tác. Revoke hiển thị trạng thái live và chặn admission mới trong khi manifest giữ nguyên. |
| **3B · Reconciliation** | Dựa trên Run Details và Operations của MVP. Khi có FinOps 2C, dùng màn hình ngân sách tháng để đối chiếu settlement. | Model hold được settle đúng tháng claim. Tool outcome lưu đúng attestation và lượt gửi giữ nguyên khi lặp thao tác. Operations, run và ledger phản ánh dữ liệu durable. |
| **4A · HTTP Connections và Operations** | Dựa trên 2A. Mở rộng read model chỉ nếu metadata hiện có chưa đáp ứng thao tác sau reload. | Import/publish cấu hình khai báo, tìm lại exact pins, rotate và đổi trạng thái theo revision. Trình duyệt chỉ nhận metadata credential đã redacted. |
| **4B · Declarative Tasks** | Task thuần có thể làm trước; HTTP task cần exact pins từ 4A. | Mở lại task draft, validate/publish đúng revision, quản lý live permission. Chạy workflow có HTTP task trên demo connector và đối chiếu receipt. |
| **4C · MCP và OAuth** | Dựa trên 2A; dùng Tasks 4B để hiển thị version MCP đã curate khi phù hợp. Tách discovery/sync và browser OAuth thành hai session nếu cần. | Sync tool mới với schema đã duyệt, cấp quyền và chạy demo read-only. Callback OAuth được allowlist, xử lý success/deny/expire/replay và đọc lại connection metadata. |
| **5A · Catalog và authoring** | Dựa trên 1, 2B và các version đã xuất bản. | Đọc canonical version đúng scope. Chọn được agent/model ngoài trang đầu. Typed editor round-trip giữ DSL và explicit pins, báo đúng validate/conflict. |
| **5B · Knowledge Access và Consent** | Dựa trên 1 và luồng deployment/run đã kiểm tra ở 3A. | Xem/revoke ACL theo deployment và exact document. Tạo/revoke consent theo deployment, dùng conversation trong admission, kiểm tra recall và trạng thái terminal theo contract hiện có. |
| **6 · Read models và chất lượng phát hành** | Chọn từng hạng mục theo nhu cầu sau các luồng chính. | Query scoped và giới hạn cho nhu cầu đã chọn, kiểm tra quyền, keyboard/mobile, lỗi và dữ liệu lớn. Việc đánh giá production dùng tiêu chí go-live riêng. |

## Quy tắc bàn giao giữa các session

- Dùng app Angular 21 hiện có, Node 22 và npm lockfile. Thêm lazy feature route và API adapter có kiểu. Dùng chung shell, `ConsoleContext`, trạng thái loading/empty/denied/error và kiểm tra responsive, keyboard, focus, CSP. Cập nhật allowlist `consoleDestination` cho deep link sau login. Hủy read/polling và dọn state khi đổi scope hoặc mất quyền. [Kiến trúc FE](../src/ControlPlane.Web/ARCHITECTURE.md) · [Quy tắc FE](../src/ControlPlane.Web/AGENTS.md)
- Backend kiểm tra subject đã xác minh, scope từ route và quyền live trên mỗi request. Giữ token trong bộ nhớ, credential và kết quả nhạy cảm ngoài browser storage, log và telemetry. Giữ working copy trong phiên khi CAS conflict. Dùng revision hoặc giá trị so sánh đúng với DTO của từng lệnh. `202` là admission đã commit, `204` xác nhận lệnh đã commit; trạng thái runtime đọc từ projection. Giữ cùng ID/payload khi khôi phục lệnh mơ hồ theo từng contract.
- Dùng `401` để xử lý phiên, `403` cho từ chối quyền/policy, `404` cho tài nguyên trong scope, `409` theo mã conflict và `422` cho validation. Với `429`/`503`, thao tác đọc có thể backoff có giới hạn. Lệnh ghi cần kiểm tra durable state và chỉ gửi lại theo contract sau khi người dùng xác nhận.
- Khi cần API mới, đưa vào vertical slice sở hữu dữ liệu với query scoped, bounded, no-tracking và policy hiện hành. Thay đổi wire contract cần cập nhật OpenAPI và route inventory theo phạm vi. Giữ exact pins, immutable versions, live grants, Temporal/replay và send-once qua ranh giới server. [Quy tắc Control Plane](../src/ControlPlane/AGENTS.md) · [Quy tắc platform](../AGENTS.md)
- Với mỗi session triển khai, build từ lockfile và chạy kiểm tra tương ứng. Ghi lệnh đã chạy, kết quả, fixture mock/thật, phần còn mở và hạng mục kế tiếp vào `IMPLEMENTATION-LOG.md`. Cập nhật `ARCHITECTURE.md` khi đổi route, state, deployment contract hoặc chiều phụ thuộc. [Hướng dẫn FE](../src/ControlPlane.Web/README.md) · [Control tests](../src/ControlPlane/Tests/README.md)

## Prompt cho từng phase

Dán prompt của phase cần làm cùng đoạn chung dưới đây vào session mới. Với phase có vài hạng mục, ghi rõ hạng mục muốn triển khai trong session và để lại trạng thái của phase trong nhật ký.

> Đọc `AGENTS.md` ở root và scope liên quan, `docs/WIONAGENT.md`, `docs/ANGULAR-UI-PLAN.md`, `src/ControlPlane.Web/ARCHITECTURE.md` và mục mới nhất của `IMPLEMENTATION-LOG.md`. Kiểm tra phần đã có trong worktree trước khi sửa. Triển khai hạng mục được chọn trên Console hiện có, đối chiếu endpoint/DTO/policy của `ControlPlane.Host` trước khi viết adapter. Tái sử dụng scope/session và test harness hiện có. Chạy build và ca kiểm thử phù hợp, ghi bằng chứng, phần còn mở và mốc tiếp theo vào nhật ký.

### Phase 0 · Hồi quy nền tảng

> Rà hồi quy nền tảng Console hiện có khi thay route, session hoặc gateway. Kiểm tra OpenIddict trên root Compose, token cục bộ trên standalone, mở deep link sau login, logout, đổi project và thu hồi quyền khi tab đang mở. Kiểm tra dùng hai tenant và dữ liệu tải chậm để phát hiện state cũ hiển thị nhầm scope. Sửa lỗi được tái hiện trong phạm vi nền tảng.

### Phase 1 · Hồi quy authoring và execution

> Rà luồng Workflows/Agents → Deployments → Runs trong browser harness hiện có. Dùng YAML/example và model mock, kiểm tra Save CAS, explicit agent/model pins, quyền editor/publisher/operator độc lập, publish lại cùng revision và admission mất phản hồi với cùng ID/payload. Trên root Compose, đối chiếu đúng một run durable, step/tool receipts, accepted output và ledger. Trên standalone, nghiệm thu đến `accepted`.

### Phase 2A · Onboarding và thành viên

> Bắt đầu bằng tạo/đổi tên organization và project, quản lý org/project membership theo `subject` đã biết. Đặt action theo access projection tương ứng. Sau khi phần này qua smoke, triển khai custom roles/bindings, service account create/rotate/revoke và Project Settings theo revision trong các hạng mục riêng. Kiểm tra last-admin guard, project admin bị từ chối ở org/sibling, token chỉ hiện một lần và pause/reopen admission có hiệu lực trên yêu cầu mới.

### Phase 2B · Catalog, credential và model grant

> Thêm register model/price version, toggle và catalog audit trên Platform. Thêm Organization Providers và Model Entitlements ở org/project. Hiển thị ID model/price version, cờ platform/org/project và trạng thái grant hiệu lực; kiểm tra provider policy và credential còn hiệu lực ở bước runtime tương ứng. Dùng đúng revision cho toggle/rotate/revoke, xóa state chứa secret khi rời scope. Nghiệm thu trên tenant từ 2A từ cấp grant mock đến publish/run; thu hồi một lớp rồi kiểm tra yêu cầu mới và replay hiện hữu theo contract.

### Phase 2C · FinOps và Audit

> Thêm màn hình budget tổng/tháng cấp org và project, org allocation theo project, org/project audit phân trang. Đọc đúng DTO: tổng dùng `expectedLimitUsd`, tháng dùng `expectedRevision`; chọn tháng UTC qua `month=YYYY-MM-01` và hiển thị rõ `null` là không giới hạn tháng. Giữ nguyên USD và độ chính xác của ledger. Kiểm tra scope reader/admin, stale update, giới hạn thấp hơn spent + reserved, và audit của lệnh thành công.

### Phase 3A · Approval theo run và revoke deployment

> Thêm panel Approvals vào Run Details và hành động revoke vào Deployment Detail. Render gate, deadline, decision và state từ API. Với một quyết định, giữ `commandId` và tải lại projection khi chưa chắc response. Revoke yêu cầu xác nhận và đọc lại quyền truy cập deployment. Dùng `refund-parallel-approval` kiểm tra approve/reject, gate quá hạn và quyết định trùng; xác minh admission mới sau revoke bị từ chối và canonical manifest giữ nguyên.

### Phase 3B · Reconciliation

> Thêm trang Reconciliation theo quyền operate, liên kết từ Operations và về run/ledger. Tách danh sách model pending và tool outcome cần đối soát, hiển thị giới hạn của projection. Dùng token counts + `evidenceId` cho model và attestation outcome + `evidenceId` cho tool. Khi kết quả mơ hồ, đọc lại trạng thái trước khi cho gửi lại theo contract. Kiểm tra model hold của tháng UTC trước, evidence conflict, settled ledger và tool receipt để xác nhận không phát sinh lượt gửi.

### Phase 4A · HTTP Connections và Operations

> Thêm danh sách HTTP Connections, import YAML, publish connection/operation, đổi state và rotate/revoke credential theo contract. Tuân theo origin do operator cấu hình và DTO khai báo. Kiểm tra metadata mà API trả về sau reload; bổ sung read slice bounded cho version/operation theo connection nếu cần cho picker và cho thao tác rotate đúng version. Thử thao tác trên version cũ, stale revision, credential đã redacted và live deny sau revoke.

### Phase 4B · Declarative Tasks

> Thêm Tasks, danh sách draft, editor, import/validate, publish revision và version permission. Dùng `P/drafts/{id}` để mở draft và mở rộng filter `kind=task` theo scoped slice nếu contract vẫn thiếu. Chọn exact task kind, connection và operation versions từ dữ liệu 4A. Hỗ trợ task thuần theo DSL hiện tại. Chạy `order-http-lookup` với connector demo, đối chiếu publication, receipt và kết quả accepted. Kiểm tra grant revoked trên lần dispatch mới theo contract.

### Phase 4C · MCP và OAuth

> Thêm project-admin UI cho server/connection/tool, discovery, xác nhận read-only cùng schema, sync phiên bản mới và cấp/thu hồi grant. Sau discovery/sync, nối OAuth begin/complete qua callback dành cho MCP, dùng redirect URI và route được operator cấu hình qua `WION_MCP_REDIRECT_URIS` và `WION_MCP_OAUTH_ROUTES`. Giữ Control Plane thực hiện token exchange, dọn code/state khỏi URL sau callback và đọc lại metadata khi result chưa rõ. Kiểm tra CAS, schema drift, expired/replayed callback và protected ERP demo bằng runner hiện có.

### Phase 5A · Catalog và authoring

> Thêm browse catalog capabilities/workflows và published version list/detail, liên kết từ Deployments và authoring. Dùng canonical definition và digest để xem/so sánh version. Bổ sung picker agent/model có phân trang và form typed cho trường DSL phổ biến, giữ JSON/YAML cho định nghĩa đầy đủ. Kiểm thử round-trip với exact pins, trường ít dùng, archived draft và conflict giữa hai tab. Compiler phía server xác nhận contract.

### Phase 5B · Knowledge Access và Consent

> Thêm Knowledge Access trong Deployment Detail để đọc/revoke document version theo policy publish. Thêm phần đồng ý Conversations theo quyền operate, mở/đọc/revoke theo ID và đưa `conversationId` vào run admission của đúng deployment. Dùng `order-agent-conversation` và runtime fixtures đang có để kiểm tra consent, expiry, revoked recall và rejected run giữ nguyên memory pointer. UI chỉ hiển thị metadata và accepted output theo quyền.

### Phase 6 · Read models và chất lượng phát hành

> Chọn một mục đã ưu tiên: run filters toàn project, approval inbox, audit filters hoặc nâng bounded pagination. Ghi rõ query, scope, dữ liệu được phép lộ và acceptance case trước khi bổ sung read slice/UI. Với inbox, bắt đầu từ gate metadata và link về run. Chỉ thêm evidence projection khi có yêu cầu nghiệp vụ và policy rõ ràng. Đo trải nghiệm keyboard/mobile và kiểm tra hai tenant trên dataset lớn, dùng harness hiện có.

**Hạng mục chọn · Runs theo trạng thái và deployment**

- `GET P/runs` nhận `status` theo durable projection gồm `accepted`, `running`,
  `cancel_requested`, `completed`, `failed`, `needs_reconciliation` và `canceled`.
  `deploymentId` dùng UUID có dấu gạch nối và khác UUID toàn số 0. Hai bộ lọc
  là tùy chọn và kết hợp bằng AND trước phân trang. Giữ mặc định
  `offset=0&limit=50`, trần offset 10.000, limit 1–100 và thứ tự
  `createdAt DESC, runId ASC`. Trả `422 request_invalid` khi bộ lọc không hợp lệ
  hoặc giá trị phân trang ngoài miền hiện có.
- Scope lấy cả org và project từ route, với subject xác thực, quyền `read`
  live, project active và RLS hiện có. Deployment ID lạ hoặc khác scope cho
  danh sách rỗng. Payload giữ đúng `RunSummary` gồm run/deployment ID,
  trạng thái, budget limit, reserved, spent, revision và thời điểm tạo.
- Nghiệm thu hai tenant có dữ liệu vượt trần offset. Tìm run nằm sau trang
  đầu của danh sách tổng, kiểm tra giao hai bộ lọc, tie-break và giới hạn
  trang. Kiểm tra quyền reader, thu hồi quyền và deployment ID khác tenant.
  Trên Chromium, dùng Tab và Enter để áp dụng, phân trang và xóa bộ lọc.
  Kiểm tra focus, bố cục 360 px, trạng thái rỗng, lỗi đọc và đổi project.

## Backlog cần chốt contract trước khi mở phase

- Tenant user lookup, invitation/SSO groups và archive/retention cần phạm vi truy cập và lifecycle riêng. Phase 2A có thể dùng `subject` đã biết.
- Knowledge library/ingestion, conversation directory, evaluation và cost export cần read/write contract có scope. Phase 5B dùng ACL/consent metadata hiện có.
- DAG editor kéo thả là bước sau editor typed. Đặt tiêu chí round-trip cho nhánh, join, approval, bindings và các trường DSL đang dùng trước khi mở implementation.

## Kiểm thử và go-live

| Kiểm tra | Lệnh và phạm vi |
| --- | --- |
| Angular build khóa dependency | `npm --prefix src/ControlPlane.Web ci` rồi `npm --prefix src/ControlPlane.Web run build`. |
| Control-only HTTP và browser | `bash src/ControlPlane/Tests/run.sh` sau locked restore/build. Kiểm tra scope, authoring, commit/admission trên PostgreSQL, dùng token cục bộ. Thêm ca HTTP/browser cùng feature trong Control Plane. |
| OIDC và runtime xuyên plane | `bash tests/run-e2e.sh --browser` trên root Compose. Kiểm tra login thật qua OpenIddict, worker receipts và accepted output với mock model. |
| Protected ERP/MCP | `bash tests/run-e2e.sh --erp` cho MCP transport và protected ERP fixture. Browser OAuth callback có ca riêng khi triển khai 4C. |
| Backend và durable outcome | `dotnet restore WionAgent.sln --locked-mode`, build và chọn suite theo plane thay đổi. Với thay đổi runtime/worker dùng `bash src/ExecutionPlane/tests/run.sh` trên hạ tầng tạm. Kiểm tra durable projections/ledger/receipt trong ca lỗi, retry, revoke và concurrent writes. |

Kết quả local với mock là baseline triển khai UI. Go-live cần xác minh issuer/redirect/TLS và provisioning trên dữ liệu giữ lại, canary provider thật với price card đã duyệt, quản lý khóa, backup/restore, migration và drain/replay, thử tải đa tenant và quy trình on-call. [Control test guide](../src/ControlPlane/Tests/README.md) · [Testing and validation](WIONAGENT.md#11-testing-and-validation) · [Production acceptance](WIONAGENT.md#production-acceptance-required-before-go-live)
