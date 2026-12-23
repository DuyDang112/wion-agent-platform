# Control Plane

Control Plane cung cấp HTTP API v1 cho tổ chức, project, authoring, publication
và vận hành workflow. `ControlPlane.Host` ghép bốn module trong một tiến trình
ASP.NET Core. Angular Console là ứng dụng riêng. Execution Plane chạy workflow
từ manifest đã publish và lệnh đã commit trong PostgreSQL.

| Thành phần | Trách nhiệm |
|---|---|
| [ControlPlane.Host](ControlPlane.Host/README.md) | DI, routing, authentication, authorization, OpenAPI, health và metrics |
| [Definitions](Modules/Definitions) | Draft workflow/agent/task, nhập YAML và catalog authoring |
| [Resources](Modules/Resources) | Model/price catalog, provider credential, HTTP connection, MCP và knowledge metadata |
| [Governance](Modules/Governance) | Directory, thành viên, role, service account, policy, entitlement và hạn mức |
| [Deployment](Modules/Deployment) | Validate, publish, release và HTTP operations qua Execution store |
| [ControlPlane.Contracts](ControlPlane.Contracts) | DTO và hợp đồng in-process |
| [ControlPlane.Web](../ControlPlane.Web/README.md) | Angular Console tại `/console/` |
| [Tests](Tests/README.md) | Integration theo module, domain, architecture và browser |

Xem [kiến trúc và ma trận quyền](architecture.md), [quy tắc sửa code](AGENTS.md)
và [HTTP API reference](../../docs/WIONAGENT.md#9-api-reference).

## Chạy Control Plane độc lập

Từ repo root, dùng Docker Compose với một project local riêng. Compose chuẩn
bị PostgreSQL và role, chạy `database-migrations`, rồi chạy
`platform-provisioning` để seed tenant demo và role local trước khi phục vụ HTTP.

```bash
docker compose -p wion-control-dev -f src/ControlPlane/compose.control.plane.yaml \
  up -d --build --wait --wait-timeout 120 console
```

| Điểm truy cập | Mặc định |
|---|---|
| Console | [127.0.0.1:8094/console/](http://127.0.0.1:8094/console/) |
| API | `http://127.0.0.1:8090` |
| Liveness / readiness | `/healthz` và `/readyz` |
| Swagger | [127.0.0.1:8090/swagger/index.html](http://127.0.0.1:8090/swagger/index.html) khi `WION_SWAGGER_ENABLED=true` |
| OpenAPI v1 | `/swagger/v1/swagger.json` |
| Metrics | `/metrics` khi `WION_METRICS_ENABLED=true` |

Đăng nhập Console bằng giá trị token local đã cấu hình. Platform admin dùng
giá trị `WION_API_PLATFORM_ADMIN_TOKEN`. Reader, editor, publisher và operator
có token riêng. Provisioning seed quyền demo theo
`WION_ORG_ID` và `WION_PROJECT_ID`. Mỗi request vẫn kiểm quyền live theo
route. Console giữ token local trong bộ nhớ.

| Cấu hình local | Mặc định hoặc vai trò |
|---|---|
| `WION_CONTROL_PORT`, `WION_CONTROL_CONSOLE_PORT` | Cổng loopback API `8090`, Console `8094` |
| `WION_INFRA_DATABASE` | Tên platform DB, mặc định `wionagent` |
| `WION_ORG_ID`, `WION_PROJECT_ID` | Scope seed của tenant demo |
| `WION_CONTROL_CONNECTION` | Kết nối module qua role `wion_control` |
| `WION_CONNECTION` | Kết nối tới Execution store qua role `wion_runtime` |

Stack độc lập hỗ trợ tạo draft, validate, publish và ghi admission/cancel vào
outbox. Dispatcher và worker của Execution Plane xử lý các lệnh này khi cùng
kết nối vào platform DB và có assignment hợp lệ. Dùng
[Compose mặc định](../../compose.yaml) để chạy luồng hoàn chỉnh với Identity,
OpenIddict, Control, Execution và Temporal. Cấu hình triển khai và thứ tự
migrate nằm trong [runbook PostgreSQL](../../deploy/postgres/README.md).

## Phát triển và kiểm thử

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore
dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
dotnet test src/ControlPlane/Tests/WionAgent.ControlPlane.Definitions.UnitTests --no-build --no-restore
bash src/ControlPlane/Tests/run.sh
```

Runner Control tạo PostgreSQL tạm, chạy HTTP suite và mở standalone Console
trong Chromium. Xem [Tests](Tests/README.md) để chạy Testcontainers, binary
rollback hoặc OIDC browser E2E. Chọn `CONFIGURATION=Release` cho runner khi đã
build solution ở Release.

Dừng host và Console của project local bằng lệnh sau. PostgreSQL và volume dữ
liệu của project vẫn sẵn sàng cho lần chạy sau.

```bash
docker compose -p wion-control-dev -f src/ControlPlane/compose.control.plane.yaml \
  stop console control-plane-host
```
