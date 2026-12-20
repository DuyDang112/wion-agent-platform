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
| Docker build `identity-api`, `control-plane-api`, `console` | Build thành công bằng lockfile. Compose khởi động trên PostgreSQL 17.4, Temporal 1.9.1, Identity DB riêng, Control Plane và shared workers. |
| `npm run test:smoke` với Edge headless | Qua trên image cuối với lockfile mới và gateway readiness probe. Bao phủ OIDC, deep link, workspace switch, desktop/mobile, quyền admin và reader, từ chối sibling project/tenant, cập nhật quyền, thu hồi membership/session và logout. |
| .NET Release build và unit test | Build 0 lỗi, 0 cảnh báo. Workflow 59 passed. Runtime 17 passed. |
| `Execution.E2E.Tests` trên PostgreSQL 17.4 và Temporal 1.9.1 riêng | 91 passed, 0 failed, 0 skipped trong 10 phút 17 giây. |

Identity DB disposable đã áp dụng migration trước khi lần khởi tạo đầu phát hiện mật khẩu seed chưa đạt chính sách. Đổi giá trị thử nghiệm đáp ứng validation và khởi động lại thành công. Browser smoke chạy lại thành công sau các chỉnh sửa nhãn chi phí, gateway DNS và kiểm tra catalog.

### Hạng mục tiếp theo

Giai đoạn 1 bắt đầu ở Authoring. Thêm route Workflows và Agents trong project, dùng danh mục example và draft APIs. Nạp `order-agent-collaboration`, lưu agent draft, pin `{id, revision}` trong workflow draft, validate rồi publish đúng revision. Bổ sung xử lý `409` khi hai phiên cùng sửa và kiểm thử vai trò `edit`/`publish` độc lập. Sau đó nối deployment detail, admission với `runId` ổn định, polling receipts, accepted output và ledger.

Kết quả trên đánh giá console local và hồi quy runtime trên dữ liệu thử nghiệm. Triển khai thực tế vẫn cần xác nhận issuer HTTPS, provisioning trên Identity DB được giữ lại, quản lý khóa, kiểm thử tải và các điều kiện go-live của dự án. [Kế hoạch giai đoạn](../../../docs/ANGULAR-UI-PLAN.md#lộ-trình-triển-khai)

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

Kịch bản smoke dùng `order-agent-collaboration` với mock model và dữ liệu fixture. Các lần chạy đầu giúp chỉnh kỳ vọng của YAML fixture thành `refund-dynamic` version 2 và selector của ô chọn model. Kết quả nghiệm thu áp dụng cho stack local và giữ điều kiện go-live trong kế hoạch dự án. [Smoke scenario](tests/authoring-smoke.mjs)

### Hạng mục tiếp theo

Giai đoạn 2 bắt đầu với onboarding và quản trị tenant. Nối tạo organization/project và cấp membership theo live policy. Tiếp theo thêm provider credential ở cấp org, catalog và entitlement theo model version, ngân sách và audit. Nghiệm thu bằng quy trình UI tạo tenant mới, cấp quyền chạy mock, rồi thu hồi quyền và quan sát publish/admission mới bị từ chối. [Lộ trình triển khai](../../../docs/ANGULAR-UI-PLAN.md#lộ-trình-triển-khai)
