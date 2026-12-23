# WionAgent Platform

WionAgent là nền tảng đa tenant để thiết kế, xuất bản và vận hành workflow AI.
Control Plane quản lý workspace, quyền, phiên bản và ngân sách. Execution Plane
chạy workflow bền vững trên Temporal, ghi approval, receipt và chi phí.
Identity Plane cung cấp đăng nhập OpenIddict cho hai Console Angular.
Stack backend dùng .NET 10 và PostgreSQL. [Kiến trúc](architecture.MD)

## Khởi động bản demo

Cần Docker Engine, Docker Compose và Python 3.9+. Chạy từ thư mục gốc.

```bash
docker compose -p wion-discovery -f compose.yaml -f compose.erp.yaml \
  -f examples/console-demo/compose.yaml up -d --build --wait --wait-timeout 150

python3 examples/console-demo/seed.py
```

Compose chạy migration và provision trước khi mở Console. Bản demo dùng model
mock, dữ liệu đơn hàng giả lập và connector ERP chỉ đọc. Tài khoản local
**`admin`** có mật khẩu mặc định **`WionAgent-Local-Demo1!`**. Cùng tài khoản
quản trị Identity, Platform và các workspace do nó tạo. Nếu đổi tên hoặc mật
khẩu, export `WION_IDENTITY_SEED_USERNAME` và `WION_IDENTITY_SEED_PASSWORD`
trước lần khởi động đầu tiên và dùng cùng giá trị khi seed. Provision giữ mật
khẩu đã có trong database. Dùng tài khoản mặc định trên stack local.

| Mở | Địa chỉ |
| --- | --- |
| Control Console | [127.0.0.1:8094/console/](http://127.0.0.1:8094/console/) |
| Identity Console | [127.0.0.1:8094/identity/](http://127.0.0.1:8094/identity/) |
| Swagger | [127.0.0.1:18090/swagger/](http://127.0.0.1:18090/swagger/) |
| Temporal UI | [127.0.0.1:8233](http://127.0.0.1:8233/) |

Nếu cổng trùng, đặt `WION_CONTROL_CONSOLE_PORT` hoặc `WION_DEMO_API_PORT`
trước khi chạy Compose. Giữ nguyên cổng Console cho database Identity đã
provision vì issuer và callback gắn với địa chỉ đó.

## Khám phá dữ liệu mẫu

Mở link script in ra, hoặc chọn **Workspaces → Wion Discovery → Order
operations**. Project **Sandbox** có sẵn để thử chuyển scope. Mỗi lần seed tạo
một workspace riêng có hậu tố khác nhau.

| Màn hình | Dữ liệu và thao tác |
| --- | --- |
| Workflows, Agents, Tasks và Catalog | Draft đã pin, phiên bản đã publish, task HTTP lookup và rule eligibility. |
| Deployments và Runs | Chạy lại workflow refund với `ORD-1001` và budget `0.05` USD. Xem output, receipt, ledger, bộ lọc Runs và một gate đang chờ trong một giờ. Mở deployment approval để tạo gate mới sau khi hết hạn. |
| Knowledge Access và Conversation Consent | Link và conversation ID từ script dẫn tới deployment có ACL tài liệu và phiên consent mẫu. |
| HTTP Connections và MCP registry | HTTP operation cùng quyền truy cập mẫu. Trong MCP, chọn **Review discovery → Discover tools** để xem schema từ ERP giả lập hoặc mở run lookup đã hoàn tất. |
| Model catalog và entitlements | Model mock cùng grant ở cấp Platform, organization và project. |
| Governance, FinOps, Audit và Identity | Membership, custom role, service account, budget tháng UTC, audit, chi phí chạy mock và client ERP trong Identity. |

**Operations → Reconciliation** hiển thị hàng đợi đối soát. Để tạo và xử lý
lỗi mô phỏng, chạy `bash tests/run-e2e.sh --browser` trên stack kiểm thử
riêng với Node.js 22 và Chromium. Luồng OAuth ngoài môi trường demo và cấu
hình provider thật có hướng dẫn riêng. [Kiểm thử](tests/README.md) ·
[Control Console](src/ControlPlane.Web/README.md)

## Dừng hoặc nâng cấp

```bash
docker compose -p wion-discovery -f compose.yaml -f compose.erp.yaml \
  -f examples/console-demo/compose.yaml down
```

`down` giữ lại dữ liệu, tài khoản và khóa Identity. Với database giữ lại từ
bản cũ, làm theo [runbook migration PostgreSQL](deploy/postgres/README.md)
trước khi khởi động worker mới.
