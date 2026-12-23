# Nhật ký triển khai Control Plane Web

Thêm một mục sau mỗi đợt triển khai và kiểm thử. Ghi phạm vi thay đổi, quyết định triển khai, kết quả quan sát được, phần còn mở và hạng mục tiếp theo. Giữ thông tin xác thực và dữ liệu nhạy cảm ngoài nhật ký.

## 2026-12-20 · Giai đoạn 0 · Nền tảng console

### Thay đổi

- Tạo ứng dụng `ControlPlane.Web` trên Angular 21, Node 22, lazy routes, strict templates và npm lockfile. Tách session, HTTP, workspace state, layout, feature và UI component. Giao diện hiện dùng tiếng Anh theo Identity Console. Giữ Angular framework 21.2.28 và cập nhật CLI/build lên 21.2.34 để dùng Vite 7.3.8 và Undici 7.30.1.
- Thêm sign-in, callback, sign-out, picker organization/project, breadcrumb, project overview, operations và platform catalog chỉ đọc. Danh mục Identity xuất hiện khi Identity API cấp quyền.
- Bổ sung `GET /v1/access`, `GET /v1/organizations/{org}/access` và `GET /v1/organizations/{org}/projects/{project}/access`. Projection dùng verified subject, membership hiện tại, route scope, thư mục tenant và policy của API trên schema SQL hiện tại.
- Tích hợp `wionagent-web` với PKCE, session trong bộ nhớ và đăng xuất bằng form antiforgery. Đăng ký chính xác logout redirect trong bước provision. Thêm gateway cùng origin qua overlay Compose, cache nội dung theo hash và CSP cho console. [Kiến trúc](ARCHITECTURE.md) · [Quy tắc FE](AGENTS.md) · [Hướng dẫn chạy](README.md)

### Kiểm thử đã quan sát

| Kiểm tra | Kết quả |
| --- | --- |
| `npm ci` và `npm run build` | Thành công trên Node 22.12 với CLI/build 21.2.34. Initial bundle khoảng 365 kB, 98 kB ước tính sau nén. |
| `npm audit --omit=dev --audit-level=high` | Audit báo 0 lỗ hổng trong dependency runtime tại lần chạy. |
| `npm audit` trên toàn bộ lockfile | Sau khi cập nhật CLI/build, còn 1 high và 15 moderate ở dependency dev/build, 0 critical. Cần theo dõi bản vá tương thích cho nhánh CLI đang dùng. |
| Docker build `identity-api`, `control-plane-host`, `console` | Build thành công bằng lockfile. Compose khởi động trên PostgreSQL 17.4, Temporal 1.9.1, Identity DB riêng, Control Plane và shared workers. |
| `npm run test:smoke` với Edge headless | Qua trên image cuối với lockfile mới và gateway readiness probe. Bao phủ OIDC, deep link, workspace switch, desktop/mobile, quyền admin và reader, từ chối sibling project/tenant, cập nhật quyền, thu hồi membership/session và logout. |
| .NET Release build và unit test | Build 0 lỗi, 0 cảnh báo. Workflow 59 passed. Runtime 17 passed. |
| `Execution.E2E.Tests` trên PostgreSQL 17.4 và Temporal 1.9.1 riêng | 91 passed, 0 failed, 0 skipped trong 10 phút 17 giây. |

Identity DB disposable đã áp dụng migration trước khi lần khởi tạo đầu phát hiện mật khẩu seed chưa đạt chính sách. Đổi giá trị thử nghiệm đáp ứng validation và khởi động lại thành công. Browser smoke chạy lại thành công sau các chỉnh sửa nhãn chi phí, gateway DNS và kiểm tra catalog.

### Hạng mục tiếp theo

Giai đoạn 1 bắt đầu ở Authoring. Thêm route Workflows và Agents trong project, dùng danh mục example và draft APIs. Nạp `order-agent-collaboration`, lưu agent draft, pin `{id, revision}` trong workflow draft, validate rồi publish đúng revision. Bổ sung xử lý `409` khi hai phiên cùng sửa và kiểm thử vai trò `edit`/`publish` độc lập. Sau đó nối deployment detail, admission với `runId` ổn định, polling receipts, accepted output và ledger.

Kết quả trên đánh giá console local và hồi quy runtime trên dữ liệu thử nghiệm. Triển khai thực tế vẫn cần xác nhận issuer HTTPS, provisioning trên Identity DB được giữ lại, quản lý khóa, kiểm thử tải và các điều kiện go-live của dự án. [Kế hoạch giai đoạn](../../docs/ANGULAR-UI-PLAN.md#lộ-trình-triển-khai)

## 2026-12-20 · Giai đoạn 1 · MVP authoring và execution

### Thay đổi

- Thêm các khu vực **Workflows**, **Agents**, **Deployments** và **Runs** theo scope project. Các feature lazy-load dùng API adapter riêng và giữ các editor, biểu mẫu và projection trong component tương ứng.
- Workflow editor hỗ trợ catalog example, nhập YAML qua API, chỉnh JSON khai báo, xem topology chỉ đọc, tạo agent draft từ import, pin revision và model version, validate, publish và archive. Khi có `409`, giữ bản đang sửa, cho so sánh bản server và chọn cách áp dụng lại. Publish lấy revision đã lưu và dựa trên quyền `publish` độc lập với `edit`.
- Deployment detail đọc manifest immutable và hiển thị version, digest, capability, model và price pins. Form chạy dùng input schema đã publish và ngân sách USD. Khi admission mất phản hồi, kiểm tra cùng `runId` trước khi gửi lại cùng payload. Trang run hiển thị trạng thái durable, step/tool receipts, ledger phân trang, yêu cầu hủy và đọc accepted output theo quyền `operate`.
- Tái sử dụng contract HTTP, schema PostgreSQL và shared workers hiện có. Thêm browser scenario `authoring-smoke.mjs` vào smoke console. [Kiến trúc FE](ARCHITECTURE.md) · [Hướng dẫn chạy](README.md)

### Kiểm thử đã quan sát

| Kiểm tra | Kết quả |
| --- | --- |
| `npm run build` và build image `console` | Qua strict template compilation và production build. Initial bundle cuối 371.40 kB, 98.92 kB transfer ước tính. Gateway readiness đã qua trên Compose. |
| `npm run test:smoke` với Edge headless, PostgreSQL 17.4, Temporal 1.9.1 và OpenIddict | Qua luồng nền tảng và MVP từ YAML/example đến accepted output. Xác nhận quyền editor/publisher/operator/reader độc lập, `409` giữ local edits, publish lại cùng revision trả cùng deployment, và reader bị từ chối route output sau khi thu hồi quyền operate. |
| Admission mất phản hồi và replay | Browser test làm mất phản hồi ở hai lần gửi, lần đầu trước khi request tới API và lần sau khi API đã trả `202`. UI giữ nguyên ID, input và budget. Đọc lại durable state thấy đúng một run `completed`, 3 model calls, `0.001104 USD` spent và `0` reserved. Replay giữ nguyên model calls và chi phí. |
| Unit regression .NET | Workflow 59 passed và Runtime 17 passed. Bộ `Execution.E2E.Tests` 91 ca ở mục giai đoạn 0 là baseline backend của đợt FE này. |

Kịch bản smoke dùng `order-agent-collaboration` với mock model và dữ liệu fixture. Các lần chạy đầu giúp chỉnh kỳ vọng của YAML fixture thành `refund-dynamic` version 2 và selector của ô chọn model. Kết quả nghiệm thu áp dụng cho stack local và giữ điều kiện go-live trong kế hoạch dự án. [Smoke scenario](../ControlPlane/Tests/Browser/authoring-smoke.mjs)

### Hạng mục tiếp theo

Giai đoạn 2 bắt đầu với onboarding và quản trị tenant. Nối tạo organization/project và cấp membership theo live policy. Tiếp theo thêm provider credential ở cấp org, catalog và entitlement theo model version, ngân sách và audit. Nghiệm thu bằng quy trình UI tạo tenant mới, cấp quyền chạy mock, rồi thu hồi quyền và quan sát publish/admission mới bị từ chối. [Lộ trình triển khai](../../docs/ANGULAR-UI-PLAN.md#lộ-trình-triển-khai)

## 2026-12-21 · Phase 3 · Control Plane độc lập

- Gateway standalone công bố chế độ đăng nhập cục bộ. Console kiểm tra token qua `/v1/access`, giữ token trong bộ nhớ, tiếp tục đến route được yêu cầu và xóa token khi đăng xuất. Gateway kết hợp dùng luồng OIDC và callback của Identity như các luồng đăng nhập qua trình duyệt hiện có. [Kiến trúc](ARCHITECTURE.md) · [Hướng dẫn phát triển](../ControlPlane/README.md)
- `npm ci`, `npm run build` và build image Console pass. Chromium trên stack Control/PG kiểm tra token sai, đăng nhập, scope, YAML import, exact pins, CAS, publish, retry admission và đọc trạng thái `accepted`. Smoke dùng route của workspace đã seed và fixture nhập YAML `refund-dynamic` version 4 hiện hành. [Smoke Control](../ControlPlane/Tests/Browser/control-smoke.mjs)
- Chromium trên stack root qua OIDC kiểm tra live membership, session revocation, publication, accepted output, receipts và ledger với model mock. Kịch bản authoring dùng chung giữa hai runner. [Smoke OIDC](../ControlPlane/Tests/Browser/console-smoke.mjs) · [Kịch bản authoring](../ControlPlane/Tests/Browser/authoring-smoke.mjs)

Phần tiếp theo của refactor là tách Workflow Worker và xây suite Execution độc lập. Control smoke dừng ở committed admission, còn smoke OIDC xuyên plane kiểm tra kết quả cuối. [Nhật ký refactor](../../docs/refactoring/temporal-workflow-planning.md#phase-4--chạy-và-test-execution-plane-riêng)

## 2026-12-23 · Contract ControlPlane.Host

- Authoring đọc lựa chọn model từ `GET /v1/organizations/{org}/projects/{project}/model-entitlements`.
  Gateway chuyển đến service `control-plane-host`. [Kiến trúc](ARCHITECTURE.md)
- Docker build Console và `tests/run-e2e.sh --browser` qua scoped authoring, thu hồi quyền,
  publication và accepted output với OpenIddict, PostgreSQL và Temporal trên stack tạm.
- Khi sửa feature authoring tiếp theo, dùng OpenAPI v1 của host và giữ URL project
  có org/project tường minh. Kịch bản hiện tại dùng mock model. [Contract](../ControlPlane/ControlPlane.Host/README.md#http-contract)

## 2026-12-23 · Tách Console khỏi backend Control Plane

- Chuyển mã Angular sang `src/ControlPlane.Web`, giữ bản build từ npm lockfile.
  Browser harness dùng chung nằm trong `src/ControlPlane/Tests/Browser`.
- `bash tests/run-e2e.sh --browser` đã build Console và chạy qua OIDC, thu hồi
  membership, authoring và accepted output trên stack tạm với model mock.
- Các thay đổi UI tiếp theo tiếp tục dùng scoped HTTP contract hiện hành. [Kiến trúc](ARCHITECTURE.md)

## 2026-12-23 · Phase 1 · Hồi quy authoring và execution

- Mở rộng browser harness dùng chung để kiểm tra revision 3 sau khi xử lý Save CAS,
  exact agent/model/price pins trong deployment và phân quyền editor, publisher,
  operator ở cả UI lẫn HTTP. Publish lại cùng revision trả cùng deployment.
  Các assertion dùng contract hiện hành của Drafts, Deployments, Catalog và Runs.
  [Authoring smoke](../ControlPlane/Tests/Browser/authoring-smoke.mjs)
- Kiểm tra mất phản hồi trước khi gửi và sau khi API trả `202`. Cả hai lượt gửi
  dùng cùng `runId`, input, budget và deployment. Status lookup phục hồi run đã
  commit. Khi replay, harness đối chiếu step/tool receipts, các dòng ledger và số
  run của deployment.

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 371,86 kB, 99,10 kB transfer ước tính. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build báo 10 cảnh báo `NU1903` cho dependency hiện có `YamlDotNet` 16.3.0. |
| `bash src/ControlPlane/Tests/run.sh` | 19 ca HTTP qua, 0 lỗi, 0 skip. Chrome headless qua luồng token cục bộ đến đúng một run `accepted`, 0 model calls và ledger rỗng trên PostgreSQL tạm. |
| `bash tests/run-e2e.sh --browser` | Qua HTTP smoke và Chrome headless trên OpenIddict, PostgreSQL 17.4 và Temporal 1.32.0. Fixture `order-agent-collaboration` có đúng một run `completed`, step receipts `review` và `verify`, một HTTP tool receipt `confirmed`, accepted output khớp UI và ledger theo giá đã pin. Replay giữ nguyên receipts, ledger và 3 model calls với `0.001104 USD` spent, `0 USD` reserved. |

Lượt root Compose đầu tiên phát hiện assertion mới kỳ vọng `eligible`, trong khi
mock verifier trả `review` cho bước nhận memory từ agent trước. Đã chỉnh assertion
theo fixture và chạy lại toàn bộ runner thành công. Kết quả xác minh provider
mock trên stack tạm. Canary provider thật và nghiệm thu production vẫn theo kế hoạch go-live.

Lượt kiểm chứng lại cùng ngày qua locked restore/build và cả hai runner.
Standalone qua 19 ca HTTP và browser smoke đến `accepted`. Root Compose qua
OIDC và toàn bộ assertion về publication, admission recovery, receipts,
accepted output và ledger.

Mốc tiếp theo là Phase 2A, bắt đầu bằng tạo/đổi tên organization và project rồi
cấp membership theo `subject` và quyền live trên Console.
[Prompt Phase 2A](../../docs/ANGULAR-UI-PLAN.md#phase-2a--onboarding-và-thành-viên)

## 2026-12-23 · Phase 2A · Onboarding và quản trị project

- Workspaces cho platform admin tạo organization. Trang organization cho org admin đổi tên, tạo project và quản lý membership. Project Overview và các trang quản trị dùng quyền project admin của đúng scope. Các trang thành viên nhận `subject` người dùng đã biết và phân trang theo `offset` / `limit`.
- Đổi tên dùng `expectedName` và giữ tên đang sửa khi server báo xung đột. Ca mất phản hồi khi tạo project dùng lại cùng ID và payload. Khi lần gửi đã commit, Console tìm project qua access projection scoped và mở đúng trang.
- Project Roles hỗ trợ tạo, cập nhật theo `expectedRevision`, gán và gỡ role theo `subject`. Role picker tải theo trang và role chỉ có bốn quyền `read`, `edit`, `publish`, `operate`.
- Service Accounts hiển thị token từ phản hồi create/rotate trong view hiện tại. Dismiss, điều hướng và mất quyền xóa token khỏi view. List chỉ đọc metadata. Rotate/revoke dùng revision của account.
- Project Settings lưu đúng `revision`, hỗ trợ admission, mutation, cờ provider và giới hạn run. Khi nhận conflict, quản trị viên xem revision mới và có thể áp lại các trường đã sửa. Backend giữ thẩm quyền đối với admission.
  [Kiến trúc Console](ARCHITECTURE.md) · [HTTP adapter](src/app/features/governance/project-governance-api.ts)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 373,80 kB, transfer ước tính 99,49 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build báo 10 cảnh báo `NU1903` hiện có cho `YamlDotNet` 16.3.0. |
| `bash src/ControlPlane/Tests/run.sh` | 19 ca HTTP qua, 0 lỗi, 0 skip trên PostgreSQL tạm. Chromium qua token cục bộ, onboarding, membership, roles, service accounts, settings và authoring tới `accepted`. |
| `bash tests/run-e2e.sh --browser` | 5 kiểm tra HTTP smoke và Chromium qua trên stack tạm dùng OpenIddict, PostgreSQL 17.4, Temporal 1.32.0 và model mock. Hồi quy authoring kiểm tra exact publication, receipts, accepted output và ledger. |
| `node --check` cho browser scripts và `git diff --check` | Qua. |

Hai browser runner xác nhận guard admin cuối cùng giữ nguyên membership,
project admin nhận `403` ở org cha và project cùng cấp, và quyền bị thu hồi
biến mất khỏi tab sau refresh. Token đã rotate và token đã revoke nhận `401`
khi dùng lại. Metadata và browser storage không chứa token. Khi pause,
admission mới trả `403` và run lookup trả `404`. Replay yêu cầu đã commit
vẫn trả `202`. Khi reopen, cùng yêu cầu mới được chấp nhận và run lookup
trả `200`.
[Onboarding smoke](../ControlPlane/Tests/Browser/onboarding-smoke.mjs) · [Governance smoke](../ControlPlane/Tests/Browser/governance-smoke.mjs)

Các lượt kiểm tra đầu phát hiện nhãn truy cập của bộ chọn role và hai vấn đề
trong fixture Settings. Đã sửa nhãn, giới hạn kiểm thử theo khoảng hợp lệ
và locator trong danh bạ, rồi chạy lại thành công cả hai runner.

Tenant user lookup và invitation tiếp tục ở backlog của kế hoạch. Canary
provider thật và nghiệm thu production còn mở. Mốc tiếp theo là Phase 2B,
bắt đầu với model/price version và trạng thái catalog trên Platform, tiếp
đến Organization Providers và model entitlements cấp org/project để nghiệm
thu publish và run mock từ tenant mới.
[Phase 2B](../../docs/ANGULAR-UI-PLAN.md#phase-2b--catalog-credential-và-model-grant)

## 2026-12-23 · Phase 2B · Catalog, credential và model grant

- Platform Model Catalog đăng ký exact model/price version qua adapter hỗ trợ,
  hiển thị hai ID và giá USD theo token, đổi trạng thái với `expectedRevision`
  và đọc audit phân trang. Sau toggle, model và rate card giữ nguyên.
- Org admin quản lý Organization Providers theo revision. Form nhập secret chỉ
  giữ giá trị trong ô nhập của view và xóa khi gửi, hủy hoặc rời scope. List chỉ
  hiển thị trạng thái, revision và sự hiện diện của credential. Khi có conflict,
  Console nạp metadata hiện tại trước thao tác tiếp theo.
- Organization và Project Model Entitlements dùng access projection hiện có.
  Project reader xem được các lớp grant và cờ provider từ Project Settings.
  Org/project admin thay đổi grant trong đúng scope. Admission đọc trạng thái
  provider hiện hành và worker kiểm tra credential theo contract trước send.
  [Kiến trúc](ARCHITECTURE.md#model-catalog-and-provider-policy)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 374,88 kB, transfer ước tính 99,72 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build báo 10 cảnh báo `NU1903` hiện có cho `YamlDotNet` 16.3.0. |
| `bash src/ControlPlane/Tests/run.sh` | 19 ca HTTP qua, 0 lỗi, 0 skip. Chromium standalone qua Phase 2B, publish và admission tới `accepted` trên PostgreSQL tạm. |
| `bash tests/run-e2e.sh --browser` | 5 kiểm tra HTTP và Chromium qua trên OpenIddict, PostgreSQL 17.4 và Temporal 1.32.0. Workflow mock trên tenant 2A hoàn tất với 3 model calls và `0.001104 USD` spent theo rate card mới, `0 USD` reserved. Replay sau revoke giữ nguyên kết quả đã ghi. |
| `bash src/ExecutionPlane/tests/run.sh --filter FullyQualifiedName~ProviderRotationTests` | Hai ca qua trên hạ tầng tạm. Worker dùng credential mới khi rotate sau claim. Khi revoke, worker không gửi, receipt thất bại và reservation được giải phóng. Transport dùng fixture. |
| `node --check` cho browser scripts và `git diff --check` | Qua. |

Browser dùng tenant từ luồng onboarding 2A để đăng ký model mock, kiểm tra
catalog audit, cấp grant ở org và project rồi publish và admit với đúng pins.
Grant OpenAI có thể hiệu lực ở cả ba lớp trong khi project policy vẫn chặn
publish. Credential OpenAI dùng dữ liệu tổng hợp trong smoke. Khi revoke grant
org, project giữ local revision và cờ enable, publish mới trả `422`,
admission mới trả `403` và lookup trả `404`. Replay của admission đã commit
vẫn trả `202`, giữ nguyên manifest, run, receipts và ledger. Tắt provider mock
cấp org cũng chặn admission mới dù grant vẫn còn.
[Catalog smoke](../ControlPlane/Tests/Browser/model-catalog-smoke.mjs)

Canary provider thật và nghiệm thu production còn mở. Mốc tiếp theo là Phase 2C,
bắt đầu từ budget tổng và budget tháng theo UTC, sau đó nối org/project audit
vào workspace đã có grant và run.
[Phase 2C](../../docs/ANGULAR-UI-PLAN.md#phase-2c--finops-và-audit)

## 2026-12-23 · Phase 2C · FinOps và Audit

- Organization Budget và Project FinOps hiển thị limit, spent và reserved
  bằng USD. Project reader đọc được budget và audit, project admin chỉnh
  budget project, org admin truy cập budget, allocation và audit cấp org.
- Budget tổng ghi `expectedLimitUsd`. Budget tháng chọn tháng UTC, gửi
  `month=YYYY-MM-01` khi đọc và ghi `expectedRevision` từ projection.
  `null` hiển thị “No monthly cap”. Cap 0 vẫn là hạn mức có hiệu lực.
- Khi xung đột, form giữ giá trị đang sửa và nạp limit cùng số dư mới để
  người dùng xác nhận baseline. Các giá trị budget và delta ledger giữ
  nguyên decimal từ JSON, kể cả phần lẻ tám chữ số ở gần trần USD.
- Allocation theo project đọc cùng tháng với trang organization và bao
  gồm project chưa phát sinh chi phí. Audit org/project phân trang và
  hiển thị action, actor, target, UTC timestamp, revision khi có.
  [Kiến trúc](ARCHITECTURE.md#finops-and-tenant-audit) · [FinOps smoke](../ControlPlane/Tests/Browser/finops-smoke.mjs)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 375,90 kB, transfer ước tính 99,91 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build báo 10 cảnh báo `NU1903` hiện có cho `YamlDotNet` 16.3.0. |
| `WION_TEST_CONTROL_P1=true dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore --filter FullyQualifiedName~MonthlyBudgetTests` | 1 ca qua, 0 lỗi, 0 skip. Race giữa cập nhật cap và reserve trả `409`, giữ đúng số dư cùng dòng ledger của claim. |
| `bash src/ControlPlane/Tests/run.sh` | 19 ca HTTP qua, 0 lỗi, 0 skip. Chromium standalone qua budget, allocation, phân trang audit và hồi quy các luồng trên PostgreSQL tạm. |
| `bash tests/run-e2e.sh --browser` | 5 kiểm tra HTTP và Chromium qua trên OpenIddict, PostgreSQL 17.4 và Temporal 1.32.0. Run mock từ 2B có `0.001104 USD` spent, được đối chiếu trong budget tháng và allocation. |
| `node --check` cho browser scripts và `git diff --check` | Qua. |

Browser gửi và đọc lại `999999999.99999999` USD, sau đó dùng đúng giá trị này
làm baseline khi ghi limit mới. Ca stale update giữ draft cho cả budget
tổng và tháng. Ca tháng tương lai kiểm tra cùng khóa tháng ở bảng tổng hợp,
cap 0 và bỏ cap bằng `null`. Audit đối chiếu actor, target và số lần cập nhật
thành công theo từng scope. Sau run mock hoàn tất, hạ project cap tổng và
tháng thấp hơn spent + reserved trả `409`, giữ nguyên hạn mức và audit.
Project reader đọc được budget và audit đúng project, cùng phép ghi và đọc
cấp org hoặc project bên cạnh trả `403`.

Canary provider thật và nghiệm thu production còn mở. Mốc tiếp theo là
Phase 3A, bắt đầu với Approvals theo run và revoke deployment.
[Phase 3A](../../docs/ANGULAR-UI-PLAN.md#phase-3a--approval-theo-run-và-revoke-deployment)

## 2026-12-23 · Phase 3A · Approval theo run và revoke deployment

- Run Details hiển thị gate, deadline UTC, state và decision từ
  `GET P/runs/{id}/approvals` theo quyền `read`. Quyền `operate` cho phép
  gửi approve hoặc reject qua dispatch Signal mặc định. Console giữ
  `commandId` và decision trong view, đối chiếu projection sau lệnh và
  chỉ cho gửi lại cùng yêu cầu khi phản hồi chưa chắc chắn và gate vẫn
  `pending` theo lần đọc mới.
- Deployment Detail dùng quyền `publish` cho xác nhận revoke. Sau lệnh,
  Console đọc lại `deployment.enabled` để hiển thị quyền truy cập và
  quyết định có hiện form admission. Cả hai luồng dùng scope/session
  và hợp đồng Control Plane hiện có.
  [Kiến trúc](ARCHITECTURE.md#deployment-and-execution) · [Browser smoke](../ControlPlane/Tests/Browser/approval-revocation-smoke.mjs)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 375,91 kB, transfer ước tính 99,92 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build báo 10 cảnh báo `NU1903` hiện có cho `YamlDotNet` 16.3.0. |
| `bash src/ControlPlane/Tests/run.sh` | 19 ca HTTP và Chromium standalone qua trên PostgreSQL tạm. Hủy xác nhận giữ deployment enabled. Revoke chặn admission mới với `403 deployment_disabled`, run ID mới trả `404`, manifest và digest giữ nguyên, revoke lặp có đúng một dòng audit. |
| `bash tests/run-e2e.sh --browser` | 5 kiểm tra HTTP và Chromium qua trên OpenIddict, PostgreSQL 17.4 và Temporal 1.32.0. Run mock từ `refund-parallel-approval` kết thúc theo các nhánh `approved`, `rejected` và `approval-timeout`. |
| `dotnet test src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests --no-build --no-restore --filter FullyQualifiedName~ApprovalTests` qua `tests/with-infrastructure.sh temporal` | 5 ca qua, 0 lỗi, 0 skip. Ca chạy lại đặt `WION_TEST_E2E=true`, `WION_TEST_INITIALIZE=false`, tắt reload cấu hình cho host test và dùng command timeout 10 giây cho admin connection. Các lần trước gặp giới hạn inotify của máy và timeout khi dọn database connector. |
| `node --check` cho ba browser scripts và `git diff --check` | Qua. |

Chromium qua OIDC xác minh reader xem gate, operator quyết định nhưng bị
từ chối revoke. Test làm mất phản hồi sau commit approve và đọc lại được
đúng decision cùng `commandId`. Với reject bị ngắt trước commit, Console
đọc projection rồi gửi lại đúng payload khi người dùng chọn retry. API
trả `204` khi lặp y nguyên quyết định, `409` khi đổi decision, đổi ID
sau quyết định đã commit hoặc gửi sau hạn. Ca quá hạn dùng một phiên bản
fixture với deadline 12 giây. Ca revoke qua OIDC làm mất phản hồi sau
commit và Console vẫn đọc được trạng thái `Revoked`.

Canary provider thật và nghiệm thu production còn mở. Mốc tiếp theo là
Phase 3B, nối Operations với Reconciliation và Run Details, sau đó đối
chiếu model hold theo tháng claim UTC và tool outcome theo receipt.
[Phase 3B](../../docs/ANGULAR-UI-PLAN.md#phase-3b--reconciliation)

## 2026-12-23 · Phase 3B · Reconciliation

- Operations mở route theo project với quyền `operate`. Hai danh sách
  model hold và tool outcome đọc riêng, mỗi danh sách hiển thị tối đa
  100 mục cũ nhất theo projection hiện hành. Link Run Details và mốc
  Usage ledger hoặc Tool receipts dùng quyền `read`.
- Model settlement gửi input, output và cached token counts dưới dạng
  JSON integer 64-bit cùng `evidenceId`. Tool gửi `confirmed_effect`
  hoặc `no_effect` cùng `evidenceId`. Console đọc lại projection sau lệnh.
  Khi phản hồi mơ hồ, lần đọc thành công mở thao tác gửi lại đúng
  target và payload. HTTP `204` xác nhận bằng chứng của chính yêu cầu.
  [Kiến trúc](ARCHITECTURE.md#reconciliation) · [Browser smoke](../ControlPlane/Tests/Browser/reconciliation-smoke.mjs)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 380,75 kB, transfer ước tính 101,23 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build báo 10 cảnh báo `NU1903` hiện có cho `YamlDotNet` 16.3.0. |
| `bash src/ControlPlane/Tests/run.sh` | 19 ca HTTP và Chromium standalone qua ở lượt chạy lại, gồm điều hướng từ Operations và trạng thái rỗng của hai danh sách. Lượt đầu hết thời gian chờ link workspace ở ca catalog. |
| `bash tests/run-e2e.sh --browser` | Qua trên OpenIddict, PostgreSQL 17.4 và Temporal 1.32.0. Chromium kiểm tra deep link và quyền reader/operator, phản hồi mất trước commit model và sau commit tool, gửi lại cùng payload và xử lý bằng chứng xung đột. |
| `node --check`, parse Python, `bash -n tests/run-e2e.sh` và `git diff --check` | Qua. |

Fixture tạo pending hold qua worker mock, rồi đặt thời điểm claim sát
cuối tháng UTC trước và chuyển khoản giữ tương ứng trong dữ liệu test
tạm. Sau settlement, đúng một dòng `reconcile` giải phóng hold và ghi
chi phí vào cả budget org và project của tháng claim. Hai budget tháng
hiện tại và số model calls giữ nguyên. Bằng chứng khác trả `409`.
Tool receipt giữ state gốc và có attestation `confirmed_effect`.
Gửi lại cùng bằng chứng trả `204`, outcome xung đột trả `409`, và bộ
đếm connector giữ đúng một lượt gửi và một hiệu ứng.

Canary provider thật và nghiệm thu production còn mở. Mốc tiếp theo là
Phase 4A, bắt đầu với HTTP Connections, import YAML và quản lý
operation version theo contract.
[Phase 4A](../../docs/ANGULAR-UI-PLAN.md#phase-4a--http-connections-và-operations)

## 2026-12-23 · Phase 4A · HTTP Connections và Operations

- Console có danh sách và trang chi tiết theo project. Quyền `read`
  xem metadata, quyền `project-admin` import YAML, publish connection
  hoặc operation, bật/tắt và rotate/revoke credential. Import dùng
  DTO của Control Plane. Publish áp dụng allowlist origin và OAuth
  token route do operator cấu hình.
- Hai read slice trong Resources trả metadata version và operation theo
  connection. Trang version trả thêm revision hiện hành và ID phiên bản
  đang gắn credential. Query dùng EF no-tracking, lọc theo scope, sắp
  xếp ổn định và giới hạn 100 mục mỗi trang. Danh sách connection hỗ trợ
  phân trang tùy chọn và giữ giới hạn mặc định 100. Các read slice dùng
  schema hiện có.
- Rotate dùng phiên bản được chọn, revoke dùng phiên bản đang gắn
  credential. Cả hai gửi revision đã đọc và tải lại metadata sau
  phản hồi. Console xóa giá trị trong ô credential khi gửi. API trả
  metadata đã redacted. [Kiến trúc](ARCHITECTURE.md#http-connections-and-operations) · [Browser smoke](../ControlPlane/Tests/Browser/http-connections-smoke.mjs)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 381,10 kB, transfer ước tính 101,30 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build báo 10 cảnh báo `NU1903` hiện có của `YamlDotNet` 16.3.0. |
| `dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore` và `dotnet format WionAgent.sln --no-restore --verify-no-changes --include …` | 63 ca kiến trúc qua, định dạng C# trong phạm vi Phase 4A qua. |
| `WION_TEST_CONTROL_P1=true dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore --filter 'FullyQualifiedName~HttpConnection\|FullyQualifiedName~RouteInventory'` | 5 ca PostgreSQL tạm qua. Xác nhận đọc pin cũ, giới hạn phân trang, scope reader, sibling project, redaction và inventory OpenAPI. |
| `bash src/ControlPlane/Tests/run.sh` | 19 ca HTTP qua. Chromium standalone đầy đủ hết thời gian chờ link workspace ở bước Model Catalog. Chạy riêng `exerciseHttpConnections` và `TaskPublicationTests` bằng cùng runner Compose tạm thì cả Chromium và ca HTTP đều qua. |
| `bash tests/run-e2e.sh --browser` | Qua ở lượt chạy lại trên OpenIddict, Chromium, PostgreSQL 17.4 và Temporal 1.32.0 với mock model và connector demo. Reader mở đúng deep link, đọc metadata và bị API từ chối ghi. |
| `node --check` cho ba browser script, `bash -n tests/run-e2e.sh` và `git diff --check` | Qua. |

Chromium xác nhận API từ chối origin ngoài allowlist, tìm lại pin operation
và cả hai version sau reload, gắn credential vào version cũ và revoke
đúng version đang gắn khi picker chọn version mới hơn. Phản hồi
`409` buộc đọc lại revision trước khi bật connection. Giá trị credential
không xuất hiện trong phản hồi đọc, DOM hoặc browser storage. Ca HTTP
kiểm tra admission sau revoke trả `403 task_permission_denied` và run
ID mới trả `404`. Hai immutable version vẫn xuất hiện với cùng digest.
Locator ban đầu hết thời gian chờ ở bộ chọn phiên bản. Lượt xác minh
dùng tên truy cập của `combobox` và hoàn tất trên cả hai chế độ đăng nhập.

Kiểm chứng OAuth client credentials với token endpoint thật và nghiệm thu
production còn mở. Mốc tiếp theo là Phase 4B, mở danh sách task draft và
nối picker theo exact connection/operation version. Sau đó publish
task revision, cấp quyền version và kiểm tra receipt của `order-http-lookup`
trên connector demo. [Phase 4B](../../docs/ANGULAR-UI-PLAN.md#phase-4b--declarative-tasks)

## 2026-12-23 · Phase 4B · Declarative Tasks

- Thêm Tasks theo scope project. Danh sách draft dùng filter
  `GET P/drafts?kind=task` và editor mở lại `GET P/drafts/{id}`.
  Editor nhập YAML, validate định nghĩa đang soạn, lưu với revision đã
  đọc và cho so sánh bản server khi có xung đột. Publisher xác nhận
  revision đã lưu trước khi publish.
- Editor dùng DSL cho HTTP, rule, decision, transform và validation.
  Picker đọc từng trang connection version và operation version từ 4A,
  rồi ghi reference `name@version` vào định nghĩa. Compiler ghim ID
  connection, ID operation và digest khi publish.
- Danh sách published versions hiện permission revision. Project admin
  xác nhận grant/revoke phiên bản cụ thể và Console đọc lại sau lệnh.
  Workflow editor ghim `taskVersions` bằng version ID và digest, rồi giữ
  cặp giá trị này khi lưu và mở lại workflow draft.
  [Kiến trúc](ARCHITECTURE.md#declarative-tasks) · [Browser smoke](../ControlPlane/Tests/Browser/tasks-smoke.mjs)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua với Node 22.23.4. Initial bundle 381,54 kB, transfer ước tính 101,35 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Giữ 10 cảnh báo `NU1903` hiện có của `YamlDotNet` 16.3.0. |
| `dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore` và `dotnet format WionAgent.sln --no-restore --verify-no-changes --include …` | 63 ca kiến trúc qua. Format qua trên hai file C# thay đổi. |
| `dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore` | 91 ca compiler và DSL qua. |
| `bash src/ControlPlane/Tests/run.sh --filter FullyQualifiedName~TaskPublicationTests` | Ca PostgreSQL tạm xác nhận đọc task draft có scope, publish revision, permission CAS và deny sau revoke. Hồi quy Chromium standalone qua. |
| `bash tests/run-e2e.sh --browser` | Qua trên OpenIddict, Chromium, PostgreSQL 17.4, Temporal 1.32.0 và connector demo. Browser xác nhận xung đột draft và grant, đúng dependency version, deep link cho reader, accepted output và deny tại dispatch. |
| `node --check` cho hai browser script thay đổi và `git diff --check` | Qua. |

Ca browser import một transform, giữ edit khi revision cũ trả `409`
và publish revision đã hợp nhất. Với HTTP, ca chọn connection version 1
và operation version 1 khi cả hai đã có version 2, rồi đối chiếu pin từ
validate với pin đã publish. Browser mở ví dụ `order-http-lookup`, đổi
`lookup.uses` sang task vừa publish và lưu version ID cùng digest vào
workflow draft. Manifest ghim đúng task version, receipt của
`task.http.v1` là `confirmed`, và accepted output là đơn demo
`ORD-1001` ở trạng thái `delivered`.

Ca revoke admit một run khác và chờ approval trước node HTTP. Khi quyền
version đã revoke, approve đưa run sang bước lookup và gateway trả
`tool_dispatch_denied`. Step ở trạng thái `failed`, danh sách tool
receipts rỗng và accepted output trả `409`. Admission mới trả
`403 task_permission_denied` rồi đọc run ID trả `404`. Receipt và
accepted output của run thành công vẫn đọc được. Các lượt xác minh
trước đã chỉnh thời điểm đọc textarea, binding của nhánh kết thúc sớm
và mã lỗi kỳ vọng của gateway HTTP.

Canary với provider hoặc token endpoint thật và nghiệm thu production
còn mở. Mốc kế tiếp là Phase 4C, bắt đầu từ danh sách MCP server,
connection và tool theo project, sau đó nối discovery, sync read-only,
cấp quyền exact version và callback OAuth.
[Phase 4C](../../docs/ANGULAR-UI-PLAN.md#phase-4c--mcp-và-oauth)

## 2026-12-23 · Phase 4C · MCP và OAuth

- Project admin có màn hình đăng ký server theo allowlist, tạo connection,
  thay hoặc thu hồi credential, và xem metadata đã redacted. Discovery
  hiển thị input/output schema để xác nhận read-only trước khi sync.
  Console gửi schema đã duyệt và connection revision. API discovery lại
  và trả `409 mcp_schema_changed` nếu schema khác bản đã duyệt. Mỗi tool
  version có grant và revision riêng.
- Callback `/console/mcp/callback` dọn query và fragment trước router
  startup. Tab project mở cửa sổ provider, nhận đúng state một lần
  qua kênh cùng origin, rồi gọi complete bằng session đã có. Control
  Plane dùng redirect và OAuth route của operator để trao đổi code.
  Console đọc lại connection metadata sau kết quả thành công hoặc mơ hồ.
  [Kiến trúc](ARCHITECTURE.md#mcp-registry-and-authorization) · [Cấu hình](README.md#connect-an-mcp-server)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua. Initial bundle 382,67 kB, transfer ước tính 102,10 kB. |
| `dotnet restore WionAgent.sln --locked-mode` và `dotnet build WionAgent.sln --no-restore` | Qua, 0 lỗi. Build có 10 cảnh báo `NU1903` hiện có cho `YamlDotNet` 16.3.0. |
| `WION_TEST_CONTROL_P1=true dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore --filter 'FullyQualifiedName~McpOAuthTests\|FullyQualifiedName~McpRegistryTests'` | 3 ca PostgreSQL tạm qua. Replay trả `409 oauth_state_invalid` và giữ đúng một token exchange. State hết hạn trả cùng mã, không gọi token endpoint và giữ nguyên connection revision. |
| `dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore` và `dotnet format WionAgent.sln --no-restore --verify-no-changes --include …` | 63 ca kiến trúc qua. Format qua trên phạm vi C# thay đổi. |
| `bash tests/run-e2e.sh --erp` | Qua trên OpenIddict, Temporal, PostgreSQL tạm và protected ERP. Sync sai revision hoặc schema trả `409` và danh mục tool vẫn rỗng. Admission lặp tạo đúng một lookup có receipt `confirmed`, accepted output đúng scope và revoke chặn admission mới. |
| `bash tests/run-e2e.sh --browser` | Qua. Hồi quy OpenIddict, startup Console, authoring, execution, approvals, HTTP Connections, Declarative Tasks và reconciliation. |
| `node --check`, parse Python, `bash -n tests/run-e2e.sh` và `git diff --check` | Qua. |

Chromium dùng protected ERP để đăng ký server và connection, discovery,
duyệt schema, sync hai phiên bản, xử lý grant revision cũ và revoke đúng
phiên bản được chọn. Ca OAuth trên browser dùng provider và phản hồi API
mô phỏng. Sau callback, URL sạch và cửa sổ không có opener. Mất phản hồi
complete vẫn dẫn tới một lần đọc lại connection metadata. Callback lặp
không gửi complete lần hai. Token exchange phía Control Plane được kiểm
tra riêng bằng PostgreSQL thật và endpoint test.

Canary authorization code qua provider HTTPS ngoài môi trường test và
nghiệm thu production còn mở. Mốc kế tiếp là 5A, bắt đầu từ danh sách
catalog và đọc canonical published version, rồi nối link từ deployment
và authoring. [Phase 5A](../../docs/ANGULAR-UI-PLAN.md#phase-5a--catalog-và-authoring)

## 2026-12-23 · Phase 5A · Catalog và authoring

- Console đọc catalog capabilities/workflows theo project. Danh sách
  published versions dùng bộ lọc kind và phân trang của Host. Deployments
  liên kết tới workflow version và các capability pin. Workflows và Agents
  liên kết tới Catalog. Màn hình version đọc canonical JSON và digest
  theo ID rồi so sánh với một ID thứ hai trong cùng project.
  [Kiến trúc catalog](ARCHITECTURE.md#project-catalog-and-published-versions)
- Picker đọc các trang draft agent còn hoạt động và model entitlements.
  Chọn một hàng sẽ ghi đúng agent revision hoặc model version đã hiển thị.
  Form typed sửa từng trường workflow, node và agent trên nguồn JSON,
  dùng `jsonc-parser` 3.3.1 đã khóa để giữ literal số, các trường DSL khác
  và agent nhúng. Giữ luồng nhập YAML và thao tác CAS theo revision. Compiler
  của Host kiểm tra định nghĩa và pin tại validate và publish.
  [Kiến trúc authoring](ARCHITECTURE.md#draft-authoring-and-publication)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci` và `npm --prefix src/ControlPlane.Web run build` | Qua với lockfile. Initial bundle 385,34 kB, transfer ước tính 102,76 kB. |
| `dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-restore -m:1` | 91 ca qua. |
| `dotnet build src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests --no-restore -m:1` | Qua, 0 lỗi. Build và compiler suite báo cảnh báo `NU1903` đã có cho `YamlDotNet` 16.3.0. |
| `bash src/ControlPlane/Tests/run.sh --filter 'FullyQualifiedName~WorkflowAuthoringTests\|FullyQualifiedName~DraftAuthoringTests'` | 5 ca HTTP và Chromium standalone qua trên PostgreSQL tạm. Chromium kiểm tra đăng nhập local, deep link, scope, authoring, so sánh canonical và phân trang agent/model. |
| `WION_TEST_CONTROL_P1=true DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore --filter 'FullyQualifiedName~PublishedManifestTests'` | 2 ca qua trên Testcontainers. Lượt đầu chạm giới hạn inotify. Tắt theo dõi cấu hình cho tiến trình test để chạy lại. |
| `bash tests/run-e2e.sh --browser` | Qua trên OpenIddict, PostgreSQL, Temporal, Chromium và mock model. Catalog trả `403` khi thiếu quyền và version ID của project khác trả `404` trong scope đang đọc. Ca task giữ exact version ID và digest qua chỉnh sửa typed, validate, publish và chạy có receipt. Các ca admission, approval, revocation và reconciliation cũng qua. |
| `node --check` cho bốn browser harness đã sửa và `git diff --check` | Qua. |

Ca hai tab kiểm tra save cũ trả `409`, giữ JSON và pins trong bản đang sửa,
đọc revision trên máy chủ rồi rebase theo thao tác tường minh. Giá trị USD
28 chữ số thập phân vẫn được lưu chính xác trong draft và compiler trả
`422`. Revision sau rebase dùng giá trị trong contract và validate thành
công. Ca archived đọc được draft qua deep link với form chỉ đọc.

Nghiệm thu production với provider thật còn mở. Mốc kế tiếp là Phase 5B,
đối chiếu DTO và policy của knowledge ACL theo deployment và consent
theo conversation trước khi nối các màn hình.
[Phase 5B](../../docs/ANGULAR-UI-PLAN.md#phase-5b--knowledge-access-và-consent)

## 2026-12-23 · Phase 5B · Knowledge Access và Consent

- Deployment Detail đọc Knowledge Access theo scope project. Mỗi hàng
  hiển thị exact document version, digest và trạng thái grant. Quyền
  `publish` cho phép xác nhận revoke từng version. Console đọc lại
  metadata sau lệnh. Trang published knowledge version trong Catalog
  cũng hiển thị metadata. [Kiến trúc](ARCHITECTURE.md#deployment-and-execution)
- Workflow có node `ConversationMemory` hiển thị form consent cho
  operator. Người dùng tạo hoặc nhập ID, xác nhận consent khi mở và có
  thể đọc hoặc revoke sau khi đối chiếu deployment. Admission chọn ID
  đã xác nhận còn hiệu lực tại deployment đang mở và giữ cùng ID trong
  request retry. Accepted output dùng quyền `operate` của Run Details.
  [Adapter](src/app/features/execution/deployment-access-api.ts)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm --prefix src/ControlPlane.Web ci` theo lockfile và `npm --prefix src/ControlPlane.Web run build` | Qua. Initial bundle 385,52 kB, transfer ước tính 102,78 kB. |
| `dotnet build src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests --no-restore -m:1` | Qua, 0 lỗi. Có cảnh báo `NU1903` đã biết cho `YamlDotNet` 16.3.0. |
| `DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false bash src/ExecutionPlane/tests/run.sh --filter 'FullyQualifiedName~ConversationMemoryTests'` | 4 ca qua với PostgreSQL và Temporal tạm. Kiểm tra recall, revoke và hết hạn trước dispatch, từ chối admission mới sau expiry, CAS khi chạy đồng thời và giữ nguyên cả run ID lẫn artifact reference của memory pointer sau run bị reject. Lượt đầu chạm giới hạn inotify của host và đã được dọn. |
| `bash tests/run-e2e.sh --browser` | Qua với OpenIddict, Chromium, PostgreSQL, Temporal và mock model. Reader đọc knowledge metadata nhưng API chặn revoke. Publisher revoke exact version, giữ digest manifest và run có ACL bị thu hồi thất bại trước model call. Operator kiểm tra consent, chặn ID lệch deployment, retry cùng payload, đọc accepted output theo quyền và thấy run reject giữ nguyên revision. Ca expiry UI dùng projection mô phỏng, expiry thực được xác minh trong runtime fixture. |
| `dotnet format --no-restore --verify-no-changes --include` trên file test runtime thay đổi, `node --check` và `git diff --check` | Qua. Formatter báo cảnh báo khi nạp workspace. |

Canary với provider thật và nghiệm thu production còn mở. Mốc kế tiếp là
Phase 6. Bắt đầu từ query, scope và dữ liệu được phép trả về cho bộ lọc
Runs theo trạng thái và deployment.
[Phase 6](../../docs/ANGULAR-UI-PLAN.md#phase-6--read-models-và-chất-lượng-phát-hành)

## 2026-12-23 · Phase 6 · Bộ lọc Runs toàn project

- `GET P/runs` nhận `status` và `deploymentId` tùy chọn. Slice
  `ListRuns` áp cả hai điều kiện trên scoped EF query trước khi phân trang,
  với `createdAt DESC, runId ASC`. Mặc định offset 0, limit 50. Offset tối
  đa 10.000, limit tối đa 100. Bộ lọc sai trả `422 request_invalid`.
  Quyền `read` live, project active và RLS giới hạn dữ liệu theo org/project.
  Projection `RunSummary` trả run/deployment ID, trạng thái, chi phí, revision
  và thời điểm tạo. [Query và ca nghiệm thu](../../docs/ANGULAR-UI-PLAN.md#phase-6--read-models-và-chất-lượng-phát-hành) ·
  [Slice ListRuns](../ControlPlane/Modules/Deployment/Deployment.Features/Features/Runs/ListRuns)
- Console lọc theo trạng thái và UUID deployment chính xác. Apply và Clear
  đưa về trang đầu. Khi đổi project, form và kết quả cũ được dọn. Mỗi trang
  hiển thị 12 hàng và đặt focus ở tiêu đề kết quả khi chuyển trang.
  [Kiến trúc](ARCHITECTURE.md#deployment-and-execution)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `dotnet restore WionAgent.sln --locked-mode -m:1` và `dotnet build WionAgent.sln --no-restore -m:1` | Qua, 0 lỗi. Build có 10 cảnh báo `NU1903` hiện có cho YamlDotNet 16.3.0. |
| `npm --prefix src/ControlPlane.Web ci --no-audit --no-fund` và `npm --prefix src/ControlPlane.Web run build` | Qua. Initial bundle 385,52 kB, transfer ước tính 102,78 kB. |
| `DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false bash src/ControlPlane/Tests/run.sh --filter 'FullyQualifiedName~RunListTests\|FullyQualifiedName~RunOutboxTests\|FullyQualifiedName~WorkflowAuthoringTests'` | 3 ca HTTP và Chromium standalone qua trên PostgreSQL tạm. Ca Runs seed 12.050 run mỗi tenant với cùng project UUID và run UUID. Bộ lọc tìm đủ run cũ nằm sau offset 10.000 của danh sách tổng. Hai trang có cùng timestamp vẫn đúng thứ tự. Deployment ID tenant khác trả rỗng trong scope hiện tại. Reader truy cập route tenant khác hoặc đọc tiếp sau khi bị thu hồi membership đều nhận `403`. |
| `WION_TEST_CONTROL_P1=true DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore --filter 'FullyQualifiedName~RouteInventoryTests\|FullyQualifiedName~EndpointRegistrationTests\|FullyQualifiedName~ModuleRegistrationTests'` | 6 ca route, policy và đăng ký DI qua trên Testcontainers. |
| `dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore` và `dotnet format WionAgent.sln --no-restore --verify-no-changes --include …` | 63 ca kiến trúc qua. Format qua trên năm file C# thay đổi, có cảnh báo khi nạp workspace. |
| `bash tests/run-e2e.sh --browser` | Hồi quy OpenIddict, PostgreSQL, Temporal, Chromium và mock model qua. Lượt này chạy trước khi chốt nhãn Status. Bản cuối qua Angular build và Chromium standalone. |
| `node --check` cho các file browser harness đã sửa và `git diff --check` | Qua. |

Ở viewport 360 × 800 px, Chromium đo chiều rộng tài liệu và viewport
đều 360 px. Bàn phím chọn được trạng thái, đi qua ô Deployment ID và nút
Apply theo thứ tự Tab. Enter áp dụng, chuyển trang và xóa bộ lọc. Focus
đến tiêu đề kết quả khi sang trang. Sau lỗi `503` mô phỏng, nút Refresh
gửi lại đúng bộ lọc. Đổi project gửi query mới ở trang đầu với hai ô lọc
trống. Hai lượt smoke đầu giúp sửa điều hướng của harness từ trang ngân
sách tổ chức và nhãn truy cập của select Status.

Còn mở bộ lọc thời gian, audit filters, nâng trần phân trang, thử tải
production và canary provider thật. Mốc kế tiếp là approval inbox. Chốt
quyền đọc và query gate đang chờ theo project, rồi hiển thị node ID,
deadline, trạng thái và link về run. Evidence projection cần yêu cầu
nghiệp vụ và policy riêng.

## 2026-12-23 · Theme và bố cục console

- Áp dụng theme tối lấy cảm hứng từ [Kiro](https://kiro.dev/) cho tiêu đề
  trang, điều hướng, bảng, biểu mẫu, trạng thái và màn hình đăng nhập.
  WionAgent dùng Geist cho văn bản và JetBrains Mono cho tiêu đề, mã định
  danh và trình soạn thảo. Angular đóng gói font WOFF2 cùng ứng dụng,
  gồm bộ ký tự tiếng Việt. [Theme](src/styles.css)
- Thanh trên dùng chung cho breadcrumb và thao tác phiên. Sidebar hiển thị
  liên kết theo quyền của workspace hiện tại. Trên mobile, Escape đóng
  menu và trả focus về nút mở. Khi chọn trang, focus chuyển đến nội dung.
  Trong danh sách, trạng thái chuyển xuống dòng riêng để mã dài dễ đọc
  ở viewport hẹp. [Bố cục](src/app/layout/console-layout.html)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm ci --offline --no-audit --no-fund` và `npm run build` | Qua theo lockfile. Initial bundle 390,95 kB, transfer ước tính 103,47 kB. |
| Chromium với dữ liệu giả lập và CSP của console | Qua ở 1440 px và 360 px. Font tiếng Việt tải từ cùng origin. Menu hỗ trợ bàn phím, danh sách hiển thị trạng thái dài, tải lại được kết quả sau HTTP 503 mô phỏng. |
| `bash src/ControlPlane/Tests/run.sh --filter …` | Ba ca RunList, RunOutbox và WorkflowAuthoring cùng smoke đăng nhập local, authoring, vận hành và đăng xuất qua trên PostgreSQL tạm. |

Phiên này dùng chế độ đăng nhập local cho smoke Control Plane. Mốc tính
năng kế tiếp vẫn là chốt query, quyền đọc và projection metadata cho
approval inbox.

## 2026-12-23 · Theme sáng và luồng workflow

- Chuyển console sang nền sáng, khung và thẻ bo tròn, icon theo chức năng
  và điểm nhấn tím. Geist dùng cho tiêu đề và nội dung. JetBrains Mono
  dùng cho mã định danh và định nghĩa. Các lối tắt trên Overview dẫn đến
  workflow drafts, published deployments và execution history.
  [Theme](src/styles.css)
- Bản nháp và deployment dùng chung sơ đồ chỉ đọc để hiển thị bước bắt đầu,
  nhánh song song, điều kiện, đường mặc định và bước hợp nhất. Sơ đồ xếp
  theo khai báo của từng bản. Bước chưa xác định được thứ tự xuất hiện
  trong danh sách riêng. [Workflow topology](src/app/shared/workflows/workflow-topology.html)
- Run Details dùng timeline theo thứ tự receipt từ API. Thẻ trạng thái
  nằm ở đầu trang. Có thể mở từng bước để xem attempt, invocation, thời
  gian và capability version. Parallel activation có icon riêng.
  [Run timeline](src/app/features/execution/run-step-timeline.html)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm ci --offline --no-audit --no-fund` và `npm run build` | Qua theo lockfile. Initial bundle 397,53 kB, transfer ước tính 104,54 kB. |
| Chromium với dữ liệu mẫu và CSP của console | Qua ở 1440 px, 1024 px và 360 px. Kiểm tra font tiếng Việt tải từ cùng origin, sơ đồ nhánh và join, trạng thái receipt, mở chi tiết bằng bàn phím và đóng menu bằng Escape. |
| `bash src/ControlPlane/Tests/run.sh --filter …` | Ba ca RunList, RunOutbox và WorkflowAuthoring cùng smoke đăng nhập local trên PostgreSQL tạm đều qua. Smoke kiểm tra sơ đồ của deployment parallel approval đã publish. |
| `bash tests/run-e2e.sh --browser` | Qua với OpenIddict, PostgreSQL, Temporal và mock model. Smoke đối chiếu invocation trên timeline với receipt từ API, kiểm tra parallel activation và quyền reader. Bản chốt vị trí badge ở đầu trang qua Chromium standalone và kiểm tra responsive. |

Mốc kế tiếp là chốt query và quyền đọc cho approval inbox. Đọc các gate
đang chờ theo scope project và liên kết từng gate về run tương ứng.

## 2026-12-23 · Bố cục console gọn hơn

- Thu gọn thang chữ, nút, biểu mẫu, bảng và khoảng cách trong các thẻ.
  Ở viewport 1440 px với dữ liệu mẫu, nút desktop từ khoảng 41 px còn
  32 px, thẻ chỉ số Overview từ 171 px còn 100 px. Thiết bị cảm ứng
  dùng nút 40 px và chữ 16 px trong ô nhập. [Theme](src/styles.css)
- Đưa Workflows, Deployments và Runs lên đầu nhóm project trong sidebar.
  Đặt nút đổi tên trong tiêu đề Overview. Bộ lọc Runs xếp trường và nút
  cùng hàng khi đủ chỗ. Timeline giữ trạng thái bên cạnh tên bước trên
  mobile, còn sơ đồ gom các nhánh và điều kiện vào nhãn gọn hơn.
  [Sidebar](src/app/layout/console-layout.html) · [Runs](src/app/features/execution/execution-views.css)

| Kiểm tra | Kết quả quan sát |
| --- | --- |
| `npm ci --offline --no-audit --no-fund` và `npm run build` | Qua theo lockfile. Initial bundle 399,56 kB, transfer ước tính 104,79 kB. |
| Chromium với dữ liệu mẫu và CSP của console | Qua ở 1440, 1024, 360 và 320 px. Kiểm tra vùng chạm, thứ tự Tab của form Runs, Escape trong menu, form đổi tên và mở receipt bằng bàn phím. |
| `bash src/ControlPlane/Tests/run.sh --filter …` | Ba ca RunList, RunOutbox và WorkflowAuthoring cùng smoke Chromium đăng nhập local đều qua trên PostgreSQL tạm với bản CSS cuối. |

Mốc tính năng kế tiếp là chốt query, quyền đọc và projection metadata
cho approval inbox.
