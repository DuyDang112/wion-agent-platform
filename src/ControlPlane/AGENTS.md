# AGENTS.md — Control Plane

Áp dụng cho `src/ControlPlane` cùng [quy tắc gốc](../../AGENTS.md). Đọc
[kiến trúc hiện hành](architecture.md) và [tài liệu nền tảng](../../docs/WIONAGENT.md)
trước khi thay đổi ranh giới hoặc hành vi. Đối chiếu endpoint, policy, caller
và transaction trong source. Các báo cáo phase ghi lại bằng chứng tại thời
điểm refactor.

<!-- BEGIN WIONAGENT CONTROL PLANE RULES -->

## Ranh giới và ownership

- Giữ một `ControlPlane.Host` với ASP.NET Core Minimal APIs. Host cấu hình DI,
  pipeline, xác thực, scope, route groups, OpenAPI và lifecycle. Đặt truy vấn,
  DbContext và điều phối transaction trong module hoặc shared PostgreSQL
  infrastructure. Giữ bootstrap trong job triển khai `Platform.Provisioning`.
- Giữ bốn module `Definitions`, `Resources`, `Governance` và `Deployment`.
  Definitions quản lý draft và nội dung khai báo. Resources quản lý catalog tài
  nguyên và credential. Governance quản lý quyền, policy, grant và budget limits.
  Deployment validate, publish và nối HTTP operations tới store của Execution.
- Mỗi module có `Domain`, `Features`, `Infrastructure`. Domain chứa invariant
  và trạng thái nghiệp vụ qua hành vi có kiểm soát. Domain chỉ dùng primitive
  thuần. Infrastructure sở hữu persistence và adapter. Features sở hữu endpoint,
  validator, handler và DTO của use case. Chia sẻ DTO hoặc hợp đồng in-process
  tối thiểu qua `ControlPlane.Contracts`. Cấm tham chiếu internals module khác,
  gọi internal HTTP hoặc tạo dependency từ Execution về Control.
- Dùng `AddDefinitionsModule`, `AddResourcesModule`, `AddGovernanceModule`,
  `AddDeploymentModule` và scanner `AddVerticalSlices`. Mỗi module tự map
  endpoint của mình. Host chọn route group và áp policy chung. Kiểm tra
  lifetime, đăng ký lặp và route trùng qua suite hiện có.
- Project routes luôn dùng `/v1/organizations/{org}/projects/{project}`.
  Giữ verb, payload, HTTP status, ProblemDetails, policy và OpenAPI metadata của
  contract hiện hành. Các schema ID lấy namespace của DTO. Dùng
  `GET P/model-entitlements` cho model selection và `O/model-providers` cho
  provider credential cấp org, trong đó `O` và `P` là prefix org và project.

## Vertical Slice và C#

- Đặt mỗi use case ở `<Module>.Features/Features/<Area>/<UseCase>/`.
  Dùng tên động từ–đối tượng và file `<UseCase>.Endpoint.cs`,
  `<UseCase>.Handler.cs`, `<UseCase>.Validator.cs` hoặc
  `<UseCase>.Mapping.cs` khi có trách nhiệm tương ứng. Đặt route dùng chung ở
  `Features/Shared/Routes/RouteConsts.cs`. Đặt lỗi và DTO dùng chung ở phạm vi
  hẹp nhất có thể. Dùng projection trực tiếp cho read đơn giản và mapping viết
  tay cho chuyển đổi phức tạp.
- Endpoint stateless triển khai `IApiEndpoint.MapEndpoint(IEndpointRouteBuilder)`.
  Dùng `static Handle`, route constraint và binding tường minh khi cần. Tiêm
  handler và validator qua tham số delegate. Dùng validator cho hình thức đầu
  vào, domain cho invariant và handler cho điều phối I/O. Truyền
  `CancellationToken cancellationToken` qua mọi I/O.
- Đặt `internal interface I<UseCase>Handler : IHandler` và
  `internal sealed class <UseCase>Handler` trong cùng file, hoặc tái sử dụng
  interface CQRS phù hợp đã có. Handler trả `Task<Result<T>>` với
  `IsFailure`, `Error`, `Value` và bộ ánh xạ HTTP hiện hành. Lỗi nghiệp vụ
  dùng Result. Cấm dùng MediatR, AutoMapper, generic CRUD/repository/Unit of
  Work và `[FromServices]` cho slice.
- Tuân `.editorconfig`, format C# gốc và SDK/package pin của solution. Dùng
  namespace theo file, UTF-8, LF, final newline, bốn space, Allman braces kể cả
  guard một dòng và một statement mỗi dòng. Dùng primary constructor cho DI
  đơn giản và positional record phù hợp cho DTO. Khi có nhiều tham số hoặc
  đối số đã wrap, đặt mỗi mục một dòng. Tách các bước LINQ và bước xử lý bằng
  dòng riêng phù hợp. Giữ `else`, `catch`, `finally` sát khối trước.
- Mục tiêu 100 cột, giới hạn 120 theo F11 và các ngoại lệ hiện có. Giữ nguyên
  literal protocol, SQL và wire names. Comment tiếng Anh, tối đa 100 cột.
  XML `<summary>`, nội dung và `</summary>` mỗi phần trên dòng riêng. Review
  class trên 200 dòng code, method trên 50 dòng và constructor trên năm
  dependency. Tách theo trách nhiệm thực tế và ghi rõ lý do khi cần giữ một
  transaction hoặc replay boundary liền mạch.

## Scope, dữ liệu và giao dịch

- Xác minh actor trước input nghiệp vụ. Bind scope một lần từ route, subject đã
  xác thực và quyền live. Giữ RLS, tenant predicates, `org-admin`/project
  policies và kiểm active project. Service account gắn đúng project, kiểm
  revision, expiry và role hiện hành. Custom role chỉ gồm
  `read`/`edit`/`publish`/`operate`. Platform admin cần quyền tenant riêng
  khi dùng route tenant.
- Đọc bằng scoped EF Core no-tracking, lọc đúng scope, chiếu DTO và giới hạn
  kết quả. Giữ tie-breaker duy nhất cho phân trang hiện có. Cấm N+1 và đưa
  entity, `DbContext` hoặc `IQueryable` qua module hoặc HTTP boundary.
- Giữ đường ghi EF có tracking của các slice đã chuyển, cùng original
  concurrency token, domain guards và audit. Giữ SQL tham số hóa cho primitive
  nguyên tử và lock/CAS cần semantics PostgreSQL trong Infrastructure hoặc
  shared Data. Kiểm chứng bằng PostgreSQL. Quyền runtime và các bảng
  run/outbox/ledger/receipt đi qua store có thẩm quyền của Execution.
- Mỗi giao dịch có một owner commit. Các writer tham gia dùng đúng connection
  và transaction. Giữ mutation và audit/outbox bắt buộc trong cùng commit.
  Giữ lock order hiện có, gồm project-policy trước run hoặc model lock, và
  budget org trước project. RPC chạy ngoài DB transaction. Cấm retry mù khi
  chưa biết side effect đã xảy ra.
- Publication ghim draft revision, versions, digest, model/price và dependency
  pins. Ghi snapshot, access, marker và audit theo đúng transaction. Dùng CAS
  cho mutable state và kiểm quyền live ở boundary. Giữ version đã publish bất
  biến. Trạng thái catalog, grant và provider đều phải cho phép exact version.
  Runtime giữ send-once receipt, lease/fence và hạch toán theo giá đã pin.
- `src/Persistence/Persistence.PostgreSql` sở hữu ánh xạ, pool theo vai trò và
  scoped connections. `Database.Migrations` sở hữu platform schema và history.
  Startup chỉ kiểm compatibility. Dùng non-owner role cho mọi host. Không sửa
  migration đã áp dụng, dùng `EnsureCreated`, tự migrate hoặc cấp owner DSN
  cho workload. Giữ credential vault tách khóa artifact và loại dữ liệu nhạy
  cảm khỏi log.

## Kiểm thử và bàn giao

- Đặt HTTP integration trong `Tests/WionAgent.ControlPlane.IntegrationTests`
  theo module, và host-level test trong `Host`. Fixture của module nằm dưới
  `Fixtures`, hạ tầng test chung dưới `Infrastructure`. Test domain và kiến
  trúc ở project chuyên trách. Browser runner ở `Tests/Browser`, Angular source
  ở `src/ControlPlane.Web`. Các suite persistence, runtime, compiler, Identity
  và cross-plane vẫn ở owner tương ứng.
- Tên test theo `Method_Scenario_ExpectedResult`. Dùng trait `Environment` cho
  `Compose`, `Testcontainers` hoặc `InProcess`. Dùng migrator thật, non-owner
  role, PostgreSQL tạm và `WebApplicationFactory` khi phù hợp. Giữ seed
  immutable và history khi dùng Respawn. Mock tại external boundary. Dùng hai
  connection và barrier có deadline cho race.
- Phủ success, validation, deny, cross-project, race và rollback theo thay đổi.
  Ca vận hành xác nhận trạng thái bền vững. Với publish, kiểm runtime đọc được
  exact manifest sau khi host tắt. Với persistence, kiểm fresh, populated
  upgrade và migrate lần hai. Tách bằng chứng PostgreSQL-only, Temporal thật
  với mock model và kiểm chứng real-provider.
- Chạy locked restore, build và suite liên quan trong
  [hướng dẫn Tests](Tests/README.md). Chạy NetArchTest, Roslyn F01–F14 và
  `dotnet format --verify-no-changes` cho phạm vi C# thay đổi. Báo lệnh cùng số
  pass/fail/skip, baseline format và blocker. Giữ thay đổi ngoài phạm vi và chỉ
  reset database của fixture.

<!-- END WIONAGENT CONTROL PLANE RULES -->
