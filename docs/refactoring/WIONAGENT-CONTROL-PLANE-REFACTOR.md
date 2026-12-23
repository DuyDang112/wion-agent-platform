# WionAgent | Refactor Control Plane thành bốn module

**Kế hoạch triển khai, đặc tả kỹ thuật, hướng dẫn Codex và kiểm thử theo phase**

Bản 1.0 · 22/12/2026 · .NET 10 · ASP.NET Core Minimal APIs · EF Core 10 · PostgreSQL

> **Quyết định chính** — Giữ một Control Plane API. Chia nghiệp vụ thành Definitions, Resources, Governance và Deployment. Mỗi module có Domain, Features và Infrastructure. Handler gọi trực tiếp DbContext cho cả command và query. Giữ Data và Migrations ở ngoài hai plane. Chuyển từng use case và chứng minh tương thích trước khi bỏ đường cũ.

Đây là đặc tả để triển khai trên checkout thực tế. Tài liệu không xác nhận build, test hay trạng thái migration hiện tại. Các tên trong ví dụ chỉ là tên đích. Phase 0 phải đối chiếu tên, route, mã lỗi, schema và quyền với source đang chạy.

[Hướng dẫn Codex](#codex) · [Kiến trúc](#arch) · [Persistence](#data) · [Mẫu C#](#examples) · [Kiểm tra format](#style) · [Testcontainers](#tests) · [Các phase](#phases) · [Prompts](#prompts) · [Nghiệm thu](#acceptance)

## Cách dùng với Codex

1. Đặt tài liệu tại `docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md` hoặc đính kèm vào phiên làm việc. Dùng prompt P0 ở mục 8 trước.
2. P0 hợp nhất phần giữa hai marker ở mục 1 vào `src/ControlPlane/AGENTS.md` theo đường dẫn thực tế. Giữ các chỉ dẫn có sẵn. Với test và shared Data nằm ngoài thư mục này, prompt yêu cầu đọc cùng quy tắc khi sửa file liên quan.
3. Mỗi prompt tạo một thay đổi có thể review và rollback độc lập. Với phase lớn, chia tiếp theo slice. Chạy lại các test đã có của phase trước. Chỉ chuyển phase khi có bằng chứng đạt tiêu chí.
4. Nếu phiên mới không còn tài liệu trong context, yêu cầu Codex đọc lại file kế hoạch và báo cáo phase gần nhất. Không dùng checklist làm bằng chứng test đã chạy.

| Phase | Thay đổi có thể kiểm tra | Điều kiện chuyển tiếp |
|---|---|---|
| [P0](#p0) · [Prompt](#prompt-p0) | Kiểm kê, chốt hành vi cũ và hướng dẫn Codex | Biết owner của từng route, bảng và transaction |
| [P1](#p1) · [Prompt](#prompt-p1) | PostgreSQL Testcontainers, migration, scope, format test | Chạy được trên DB trống và DB nâng cấp |
| [P2](#p2) · [Prompt](#prompt-p2) | Khung bốn module, DI, contracts, ràng buộc dependency | Host chạy, route và auth không đổi |
| [P3](#p3) · [Prompt](#prompt-p3) | Definitions, lát cắt cập nhật và đọc draft | Domain, EF, Result, concurrency và audit cùng hoạt động |
| [P4](#p4) · [Prompt](#prompt-p4) | Resources, catalog, connection, knowledge | Đọc đúng scope, giữ nguyên version và bảo mật |
| [P5](#p5) · [Prompt](#prompt-p5) | Governance, policy, permission, budget | Quyền hiện hành, tranh chấp và rollback đúng |
| [P6](#p6) · [Prompt](#prompt-p6) | Deployment, compiler, publication và admission | Runtime độc lập đọc được bản publish, không ghi dở |
| [P7](#p7) · [Prompt](#prompt-p7) | Chuyển hẳn sang module, xóa phần dư, kiểm thử hồi quy | Build, format, migration, E2E, rollback có bằng chứng |

<a id="codex"></a>

## 1. AGENTS.md dành cho Codex

Chỉ hợp nhất nội dung trong cặp marker dưới đây vào hướng dẫn cục bộ. Đặt marker trong file đích để chạy lại P0 không nhân đôi nội dung.

<!-- BEGIN WIONAGENT CONTROL PLANE RULES -->

### WionAgent Control Plane

- Đọc hướng dẫn gốc, hướng dẫn trong phạm vi file sửa, kế hoạch Control Plane và báo cáo phase trước. Kiểm tra code thực tế trước khi đặt tên hoặc thay đổi behavior. Chỉ triển khai phase được yêu cầu.
- Dùng .NET 10, Minimal APIs, EF Core 10 và Npgsql theo phiên bản tương thích đã pin. Tuân thủ snake_case hiện hữu. Giữ authentication, authorization, OpenAPI, logging và telemetry của WionAgent. Không mang nghiệp vụ Marketplace, JWT refresh flow hay provider mới vào refactor.
- Giữ bốn module Definitions, Resources, Governance, Deployment. Mỗi module có Domain, Features, Infrastructure. API chỉ compose, map endpoint và middleware. Contracts chỉ chứa API liên module và DTO thuần. Không tham chiếu internals của module khác.
- Dùng VSA và CQRS thủ công. Một use case có endpoint, handler, DTO và validator khi có đầu vào cần kiểm tra. Dùng `internal interface I<UseCase>Handler : IHandler` cùng `internal sealed class <UseCase>Handler(...) : I<UseCase>Handler` theo mẫu. Đặt cả hai trong cùng file Handler. Không thêm interface cho từng helper. Không MediatR, AutoMapper, repository, generic service, Unit of Work bọc DbContext hoặc `[FromServices]`.
- Endpoint triển khai `IApiEndpoint`, đăng ký bằng `MapEndpoint(WebApplication app)`. Dùng `RouteConsts`, static `Handle`, `[FromBody]` hoặc `[FromRoute]` phù hợp, tiêm validator và handler trực tiếp, truyền `CancellationToken cancellationToken`. Giữ HTTP status, payload, auth, metadata và route cũ.
- Handler trả `Task<Result<T>>`. Tái sử dụng Result và error mapping hiện có. Mẫu dùng `IsError`, `Errors.ToProblem()` và `Value`. Nếu repo dùng `IsFailure/Error`, giữ API hiện có và cùng cấu trúc điều khiển. Không tạo thêm họ Result. Không throw cho business failure.
- Command dùng trực tiếp scoped DbContext, tải state có tracking, gọi hành vi domain, lưu đúng thay đổi và audit/outbox bắt buộc cùng transaction. Query dùng trực tiếp DbContext, `AsNoTracking`, projection, lọc scope và phân trang ổn định. Không trả IQueryable hoặc EF entity qua API.
- Ưu tiên EF Core cho cả đọc và ghi. Chỉ dùng SQL tham số hóa trong Infrastructure hoặc shared Data khi EF/provider không biểu diễn được semantics cần thiết. Ghi lý do và có test PostgreSQL. Giữ nguyên primitive nguyên tử đang thuộc Execution Plane.
- Rich Domain bảo vệ invariant, lifecycle và transition. Không public setter cho state nghiệp vụ. Domain độc lập EF, Npgsql, HTTP, logger và DI. Validator kiểm tra hình thức request. Handler điều phối I/O. Mapping viết tay bằng extension methods.
- Data và Migrations ở ngoài hai plane. Giữ một nguồn ánh xạ vật lý, một lịch sử migration nền tảng và một quy trình migrate. Không đặt migration trong module, không `EnsureCreated`, không tự migrate khi API hoặc worker khởi động.
- Scope tổ chức, project, actor và quyền phải do server xác thực. Tôn trọng RLS, lock order, CAS, digest, pins, audit, idempotency và cancellation. Không ghi đè run/ledger/receipt từ Control Plane. Không ghi prompt, secret, connection string, token hay object nhạy cảm vào log.
- Dùng namespace theo file, bốn space, Allman braces kể cả guard return, positional record cho DTO, primary constructor cho DI. Handler internal sealed. Endpoint và validator dùng public class theo mẫu khi scanner yêu cầu. Mỗi dependency và mỗi trường DTO nhiều dòng nằm một dòng riêng. Có dòng trống giữa các bước logic, giữa member và giữa các type.
- Mục tiêu 100 cột code, tối đa 120. Comment tiếng Anh ngắn, tối đa 100 cột gồm cả indent. `/// <summary>`, nội dung và `/// </summary>` phải ở các dòng riêng. Chỉ giải thích invariant, lý do hoặc ràng buộc khó thấy. Không viết comment lặp lại tên hàm.
- Dùng `<UseCase>.Endpoint.cs`, `<UseCase>.Handler.cs`, `<UseCase>.Validator.cs`, `<UseCase>.Mapping.cs` theo mục 5. Tách class theo trách nhiệm và lý do thay đổi. Không tách helper chỉ để đạt số dòng.
- Đăng ký qua `AddDefinitionsModule`, `AddResourcesModule`, `AddGovernanceModule`, `AddDeploymentModule`. Dùng các scanner hiện có cho handler, validator và endpoint. Kiểm tra type internal, lifetime và duplicate route bằng test.
- Test xUnit, Testcontainers.PostgreSql, Respawn và NetArchTest.Rules. Dùng Roslyn cho quy tắc source. Dùng Moq cho external boundary khi cần, Bogus có seed cho test data. Không mock DbContext, không thay PostgreSQL bằng InMemory hoặc SQLite cho integration test.
- Chạy build, test phase, regression, architecture, style và format. Báo lệnh, số test đã chạy, thất bại, skip và blocker. Giữ nguyên thay đổi ngoài phạm vi. Không sửa lịch sử migration đã áp dụng, không tự deploy, không chạy thao tác reset trên database ngoài fixture.

<!-- END WIONAGENT CONTROL PLANE RULES -->

<a id="arch"></a>

## 2. Kiến trúc đích và quyền sở hữu

### 2.1 Cấu trúc solution

Giữ prefix `WionAgent.` nếu solution đang dùng. Mỗi dòng có hậu tố Domain, Features, Infrastructure dưới Modules là một project. Các tên ở Persistence đại diện cho project ngoài hai plane đã có. Không tạo project song song chỉ để đổi tên.

```text
src/
  BuildingBlocks/
  Persistence/
    Persistence.PostgreSql/
      Entities/
      Configurations/
      DbContexts/
      Tenancy/
      Transactions/
    Database.Migrations/
      PlatformDbContext.cs
      PlatformDesignTimeDbContextFactory.cs
      Migrations/
      MigrationRunner.cs
  ControlPlane/
    ControlPlane.Api/
      Program.cs
      Composition/
    ControlPlane.Contracts/
      Definitions/
      Resources/
      Governance/
      Deployment/
    Modules/
      Definitions/
        Definitions.Domain/
        Definitions.Features/
        Definitions.Infrastructure/
      Resources/
        Resources.Domain/
        Resources.Features/
        Resources.Infrastructure/
      Governance/
        Governance.Domain/
        Governance.Features/
        Governance.Infrastructure/
      Deployment/
        Deployment.Domain/
        Deployment.Features/
        Deployment.Infrastructure/
  ExecutionPlane/
tests/
  WionAgent.ControlPlane.Domain.Tests/
  WionAgent.ControlPlane.Architecture.Tests/
  WionAgent.ControlPlane.IntegrationTests/
  WionAgent.Persistence.IntegrationTests/
  WionAgent.Execution.E2E.Tests/
```

Tận dụng project test tương đương. Giữ bootstrap, SDK, Identity, workflow compiler và host riêng nếu checkout đã có. Bốn module là ranh giới nghiệp vụ. Không đổi schema PostgreSQL, tách database hoặc tạo bốn microservice chỉ vì thay cấu trúc project.

### 2.2 Ownership và use case

| Module | Sở hữu | Hành vi cần bảo vệ | Điểm dò trong checkout |
|---|---|---|---|
| Definitions | Agent, workflow, capability/task, draft và nội dung version | Chỉ sửa draft hợp lệ, revision tiến đúng một lần, graph có tham chiếu hợp lệ | `Features/Drafts`, phần biên tập trong `Authoring` |
| Resources | Metadata model, connection, MCP registry, knowledge source nếu đã có | Version đã pin bất biến, reference hợp lệ, không lộ secret | `Catalog`, `McpRegistry`, provider/connection configuration |
| Governance | Membership, permission, grant, policy, budget configuration và guardrail hiện có | Actor đủ quyền, giới hạn hợp lệ, revoke có hiệu lực, audit đúng | `Governance`, directory, model entitlement, project settings |
| Deployment | Compile, validate dependency, publish, quản lý release, API vận hành run | Pin đúng version, manifest nhất quán, publish nguyên tử, admission qua owner hiện có | `AuthoringCompiler`, `PublishWorkflow`, `Runs/RunEndpoints` |

**Ranh giới dễ nhầm**

- Definitions quản lý bản nháp. Deployment điều phối publish. Nếu bảng published nằm ở `execution.*` và có shared writer, tiếp tục dùng writer đó. Chỉ có một nơi tạo immutable version và deployment. Không thêm trạng thái Published vào bảng cũ nếu baseline biểu diễn bằng bản ghi bất biến riêng.
- Resources sở hữu mô tả model và connection. Governance quyết định ai được dùng. Vault giữ credential. Runtime tiếp tục kiểm tra quyền đang hiệu lực khi chạy.
- Governance cấu hình limit. Execution FinOps sở hữu reservation, spent và ledger. API không tự cộng trừ ledger. Lệnh tạo project giữ nguyên tính nguyên tử giữa directory và admission settings, kể cả trigger sẵn có.
- Deployment giữ endpoint tương thích cho start/cancel/approval nếu chưa có module vận hành riêng. Handler chỉ gọi contract có thẩm quyền của operation đó. Không chuyển Temporal, dispatch, lease hoặc workflow state machine vào Deployment.
- Nếu source có tính năng chưa khớp bảng trên, P0 ghi rõ owner và lý do. Giữ nguyên feature đã hoạt động. Không phát triển thêm memory, knowledge ingestion, Code Mode hoặc A2A trong đợt di chuyển này.

### 2.3 Project references và DI

| Project | Được tham chiếu trực tiếp | Cấm |
|---|---|---|
| `X.Domain` | BCL, primitive thuần như Result, identity, value object chung | EF, HTTP, Infrastructure, Features, module khác |
| `X.Infrastructure` | Domain cùng module, Contracts, shared Data, EF/Npgsql | Features, host, Migrations, module khác |
| `X.Features` | Domain và Infrastructure cùng module, Contracts, endpoint abstractions, EF, shared Data nếu inject context chung | Features/Infrastructure/Domain của module khác, migrator |
| `ControlPlane.Contracts` | DTO, scoped ID, Result và primitive thuần | DbContext, IQueryable, entity, HTTP, workflow runtime |
| `ControlPlane.Api` | Extension đăng ký của bốn module và adapter cần compose | Logic nghiệp vụ, truy vấn trực tiếp trong endpoint cũ đã chuyển |
| Shared Data | EF/Npgsql và primitive dùng chung | Bất kỳ module Control Plane, host, worker hay Migrations |
| Migrations | Shared Data, provider, tooling | Host và feature |
| Execution Plane | Shared Data, shared runtime/publication contracts, thành phần runtime hiện hữu | Module Control Plane, ControlPlane.Api và migration runner khi chạy |

Đặt `AddXModule` ở Features để gọi `AddXInfrastructure` rồi scan assembly Features. Nếu shared Data đăng ký một context chung, host gọi đúng một lần. Không tạo vòng `Features → Infrastructure → Features`. Scanner phải tìm được handler internal và map interface cụ thể tới implementation scoped. Validator và endpoint đăng ký theo convention hiện có. Endpoint không giữ scoped handler trong singleton.

Giao tiếp liên module trong process qua contract hẹp, ví dụ `IDefinitionSnapshotReader`, `IResourceVersionReader`, `IPublicationPolicyEvaluator`. Trả snapshot bất biến có scope, version, revision hoặc hash cần kiểm tra. Tái sử dụng contract có sẵn trước khi thêm tên mới. Không trả object có tracking cho module khác. Contract runtime dùng chung tiếp tục nằm ngoài Control Plane.

### 2.4 Một vertical slice mẫu

```text
Definitions/
  Definitions.Domain/
    Agents/
      AgentDraft.cs
      AgentErrors.cs
    Workflows/
    Capabilities/
  Definitions.Features/
    DependencyInjection.cs
    Features/
      Agents/
        UpdateAgentDraft/
          UpdateAgentDraft.Endpoint.cs
          UpdateAgentDraft.Handler.cs
          UpdateAgentDraft.Validator.cs
          UpdateAgentDraft.Mapping.cs
        GetAgentDraft/
          GetAgentDraft.Endpoint.cs
          GetAgentDraft.Handler.cs
        Shared/
          AgentDraftResponse.cs
      Shared/
        Routes/RouteConsts.cs
        Errors/DefinitionsErrors.cs
  Definitions.Infrastructure/
    DependencyInjection.cs
    Persistence/
      AgentDraftPersistenceMapping.cs
```

Mẫu này dùng shared context trực tiếp. Infrastructure chứa mapping giữa state lưu trữ và domain, đăng ký module hoặc adapter provider thực sự cần thiết. Nếu dùng context hẹp của module, đặt tại Infrastructure, áp dụng lại đúng configuration của shared Data và xác minh parity. Không bắt buộc tạo thêm DbContext cho mỗi module.

<a id="data"></a>

## 3. Đặc tả persistence và tính nhất quán

### 3.1 Data và Migrations dùng chung

1. Kiểm kê context đọc, context ghi, model snapshot, history table, SQL bổ trợ và factory đang tồn tại. Hai plane có thể cùng dùng Data và cùng được provision bằng artifact Migrations bên ngoài. Giữ đường dẫn build/test đang dùng. API và worker không khởi động migrator.
2. Ưu tiên dùng lại context ghi đã scope đúng. Nếu chỉ có `ControlReadDbContext` read-only, giữ đặc tính read-only. Bổ sung context ghi Control trong shared Data hoặc context hẹp ở module bằng cấu hình có sẵn. Không vô hiệu hóa read-only guard toàn hệ thống.
3. Một bảng có một relational mapping chuẩn trong shared Data. `PlatformDbContext` bên ngoài tổng hợp mapping để tạo migration. Đối chiếu cột, provider type, nullability, keys, indexes, concurrency token, default, precision và converter. Không tạo migration cho thay đổi namespace thuần.
4. Shared Data giữ persistence row trung lập. Handler load tracked row, rehydrate aggregate bằng factory thuần, gọi behavior rồi map các field được phép vào đúng row. Không gắn Domain của Control vào shared Data. Nếu baseline đã có mapping trực tiếp aggregate không tạo dependency ngược, giữ cách đó và bỏ bước mapping dư thừa.
5. Nếu schema thật cần đổi, yêu cầu diff, lý do, migration mới bằng pipeline hiện có, test fresh install, nâng cấp DB có dữ liệu và tương thích binary trước. Mở rộng trước, chuyển reader/writer sau và dọn cấu trúc cũ bằng thay đổi riêng. Không xóa snapshot, sửa migration cũ hoặc tái tạo DB thật.
6. Giữ raw canonical JSON, encoding, hash, scope key và precision của dữ liệu lịch sử. Không chuyển text sang jsonb khi có byte-level digest. Phân biệt SQL của migration cho RLS, grant, trigger với SQL runtime.

### 3.2 Luồng command và query

| Bước | Command | Query |
|---|---|---|
| Endpoint | Binding và FluentValidation, xác thực theo policy đang có | Binding route/filter, validate paging |
| Handler | Lấy actor/scope đáng tin cậy, kiểm quyền, đọc tracked state | Lọc theo scope tin cậy ngay trong LINQ |
| Domain | Factory hoặc behavior trả Result, không I/O | Projection trực tiếp sang DTO |
| Persistence | Áp dụng diff, concurrency token và audit/outbox cần thiết, `SaveChangesAsync` | `AsNoTracking`, `Select`, sort có khóa phụ duy nhất, giới hạn kích thước |
| Kết quả | Map DTO sau thành công, giữ idempotency | Detail thiếu trả lỗi theo baseline, list rỗng trả collection rỗng |

- Dùng `Include` khi thực sự cần graph. Với list, kiểm tra N+1 bằng interceptor đếm command và kiểm tra thứ tự khi sort key trùng. Không gọi `ToListAsync` trước khi lọc hoặc phân trang. Không chạy nhiều thao tác song song trên cùng DbContext.
- Scope phải được bind trên đúng connection và transaction dùng bởi EF. Nếu RLS dựa trên `SET LOCAL`, mở transaction và bind trước truy vấn đầu tiên, kể cả query. Reuse cơ chế xác thực hiện có, không lấy tenant từ body. Test tái sử dụng pooled connection giữa hai scope.
- Một lần `SaveChangesAsync` đủ cho các ghi cùng context nếu không cần bảo vệ bước đọc trước đó. Khi cần lock, nhiều lần save hoặc nhiều context, dùng transaction rõ ràng. Chia sẻ **cùng DbConnection và DbTransaction**, enlist bằng `UseTransactionAsync` khi phù hợp. Cùng connection string hoặc cùng DI scope chưa đủ.
- Một owner duy nhất commit. Khi Result lỗi, exception hoặc hủy trước commit, rollback và dispose scope. Không dùng lại tracker đang chứa thay đổi thất bại. Không gọi dịch vụ ngoài trong transaction. Không dùng post-commit publish trực tiếp cho sự kiện bắt buộc giao tin cậy.
- Nếu mất phản hồi commit, tra khóa idempotency và fingerprint đã lưu trước khi thử lại. Không tự retry mutation chưa rõ kết quả. Giữ thứ tự lock đã xác nhận ở P0.

### 3.3 Kết quả lỗi và race condition

| Tình huống | Hành vi mong đợi | Chứng cứ |
|---|---|---|
| Request sai định dạng | `Results.ValidationProblem` hoặc contract cũ | Handler chưa ghi dữ liệu |
| Draft sai trạng thái | Domain trả typed error | Không thay revision hay audit thành công |
| Không thấy hoặc ngoài scope | Giữ chính sách 404/403 cũ | Không rò rỉ dữ liệu project khác |
| Hai người sửa cùng revision | So sánh expected revision và dùng EF concurrency token trên update | Một thành công, một conflict, một lần tăng revision |
| Hai create cùng business key | Unique constraint trong DB, map lỗi đúng constraint được biết | Một row, request còn lại theo conflict/idempotency contract |
| Lỗi hạ tầng ngoài dự kiến | Middleware xử lý, log một lần theo chuẩn | Không chuyển mọi lỗi DB thành business conflict |
| Caller hủy | Truyền cancellation, không nuốt exception | Không commit dở, phân biệt hủy với commit chưa rõ |

Nếu token là revision do ứng dụng quản lý, cấu hình `IsConcurrencyToken()`, kiểm tra revision client trên dữ liệu đã load, tăng đúng một lần và để EF so original value khi ghi. Nếu dùng token do DB sinh, để DB quản lý. Không thêm revision vào wire contract khi API đang dùng ETag hoặc token khác. Catch `DbUpdateConcurrencyException` đúng phạm vi. Chỉ map unique violation khi khớp SQLSTATE và tên constraint đã biết. `AnyAsync` là kiểm tra sớm, không bảo đảm loại trừ race.

### 3.4 Ngoại lệ raw SQL

Thử LINQ, provider translation và API EF phù hợp trước. Chỉ xem xét bulk API khi không bỏ qua behavior, audit hoặc CAS. Nếu EF không diễn đạt được lock/atomicity hay tính năng PostgreSQL bắt buộc, ghi một dòng vào danh mục SQL của phase.

| Use case | EF thiếu gì | Vị trí SQL | Kiểm soát | Test bắt buộc |
|---|---|---|---|---|
| Ví dụ khóa giao dịch theo project, nếu baseline có | Không có provider API tương đương đã xác minh | Primitive giao dịch hiện hữu ở shared Data | Tham số hóa, đúng transaction và lock order | Hai connection tranh chấp cùng project và một project khác |

Mỗi ngoại lệ cần owner, thử nghiệm EF, lý do giữ SQL, cách gỡ và integration test. Không thêm SQL trực tiếp trong handler. Không tạo wrapper CRUD để che SQL. Lý do “nhanh hơn” thiếu bằng chứng không đủ điều kiện. Quy tắc này áp dụng cho code Control Plane được refactor. Không viết lại SQL xử lý lease, admission hay ledger của Execution Plane trong scope này.


<a id="examples"></a>

## 4. Mẫu C# chuẩn để Codex làm theo

Ví dụ dùng một draft có instruction dạng cột, revision do ứng dụng tăng và audit trong cùng context. Nếu source lưu JSON, dùng codec và factory đã kiểm chứng để giữ nguyên trường khác. Đây là mẫu trình bày và phân công trách nhiệm, cần ghép với Result, scope, auth policy, route, tên row, audit và error code thật. Không sinh schema hay route mới từ ví dụ.

**Giả định của mẫu** — Endpoint đã áp dụng policy tương ứng. `ICurrentProject` lấy scope từ server. Context đã bind RLS cho toàn bộ thao tác, transaction bao ngoài nếu cơ chế bind yêu cầu. Khóa row bao gồm phạm vi thích hợp và `Revision` là concurrency token. Mẫu giữ style Shipment, bao gồm braces cho guard, blank line, handler interface và mapping thủ công.

### 4.1 Request, response và command endpoint

```csharp
public sealed record UpdateAgentDraftRequest(
    Guid DraftId,
    long ExpectedRevision,
    string Instruction);

public sealed record AgentDraftResponse(
    Guid DraftId,
    long Revision,
    string Instruction);

public class UpdateAgentDraftApiEndpoint : IApiEndpoint
{
    public void MapEndpoint(WebApplication app)
    {
        app.MapPut(RouteConsts.UpdateAgentDraft, Handle)
            .RequireAuthorization(DefinitionsPolicies.EditDraft);
    }

    private static async Task<IResult> Handle(
        [FromBody] UpdateAgentDraftRequest request,
        IValidator<UpdateAgentDraftRequest> validator,
        IUpdateAgentDraftHandler handler,
        CancellationToken cancellationToken)
    {
        var validationResult = await validator.ValidateAsync(request, cancellationToken);
        if (!validationResult.IsValid)
        {
            return Results.ValidationProblem(validationResult.ToDictionary());
        }

        var response = await handler.HandleAsync(request, cancellationToken);
        if (response.IsError)
        {
            return response.Errors.ToProblem();
        }

        return Results.Ok(response.Value);
    }
}
```

Đặt response vào file DTO dùng chung trong feature Agents nếu cả command và query dùng nó. Không ép route hiện tại đổi sang PUT. Nếu route mang ID, lấy ID từ route và kiểm soát trường ID trùng trong body theo contract hiện hữu.

### 4.2 FluentValidation

```csharp
public class UpdateAgentDraftRequestValidator : AbstractValidator<UpdateAgentDraftRequest>
{
    public UpdateAgentDraftRequestValidator()
    {
        RuleFor(request => request.DraftId).NotEmpty();
        RuleFor(request => request.ExpectedRevision).GreaterThanOrEqualTo(0);
        RuleFor(request => request.Instruction).NotEmpty();
    }
}
```

### 4.3 Rich Domain

Ví dụ tối giản cho một invariant. Khi tích hợp, giữ đủ trạng thái, canonicalization, giới hạn và quy tắc no-op thực tế. Factory rehydrate được gọi với dữ liệu đã giải mã và kiểm tra hợp lệ. Dữ liệu hỏng phải được phát hiện, không lặng lẽ thay bằng giá trị mặc định.

```csharp
public sealed class AgentDraft
{
    public string Instruction { get; private set; }

    public long Revision { get; private set; }

    public bool IsEditable { get; }

    private AgentDraft(
        string instruction,
        long revision,
        bool isEditable)
    {
        Instruction = instruction;
        Revision = revision;
        IsEditable = isEditable;
    }

    public static AgentDraft Restore(
        string instruction,
        long revision,
        bool isEditable)
        => new(instruction, revision, isEditable);

    /// <summary>
    /// Rejects edits made against a stale draft revision.
    /// </summary>
    public Result<long> UpdateInstruction(
        string instruction,
        long expectedRevision)
    {
        if (!IsEditable)
        {
            return AgentErrors.DraftNotEditable;
        }

        if (expectedRevision != Revision)
        {
            return AgentErrors.RevisionConflict;
        }

        if (string.IsNullOrWhiteSpace(instruction))
        {
            return AgentErrors.InvalidInstruction;
        }

        Instruction = instruction;
        Revision++;

        return Revision;
    }
}
```

### 4.4 Command handler

```csharp
internal interface IUpdateAgentDraftHandler : IHandler
{
    Task<Result<AgentDraftResponse>> HandleAsync(
        UpdateAgentDraftRequest request,
        CancellationToken cancellationToken);
}

internal sealed class UpdateAgentDraftHandler(
    ControlDbContext context,
    ICurrentProject project,
    TimeProvider timeProvider,
    ILogger<UpdateAgentDraftHandler> logger)
    : IUpdateAgentDraftHandler
{
    public async Task<Result<AgentDraftResponse>> HandleAsync(
        UpdateAgentDraftRequest request,
        CancellationToken cancellationToken)
    {
        var row = await context.AgentDrafts
            .AsTracking()
            .SingleOrDefaultAsync(
                x => x.OrganizationId == project.OrganizationId
                    && x.ProjectId == project.ProjectId
                    && x.Id == request.DraftId,
                cancellationToken);

        if (row is null)
        {
            return AgentErrors.DraftNotFound(request.DraftId);
        }

        var draft = row.MapToDomain();
        var update = draft.UpdateInstruction(request.Instruction, request.ExpectedRevision);
        if (update.IsError)
        {
            return update.Errors;
        }

        row.ApplyChanges(draft);

        var audit = DraftAudit.Create(
            row,
            project.ActorId,
            timeProvider.GetUtcNow());

        context.DraftAudits.Add(audit);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
            when (exception.Entries.Count == 1 && exception.Entries[0].Entity == row)
        {
            return AgentErrors.RevisionConflict;
        }

        logger.LogDebug("Saved draft {DraftId} at revision {Revision}", row.Id, row.Revision);

        return row.MapToResponse();
    }
}
```

Nếu có transaction do caller sở hữu, caller chỉ báo thành công sau commit. Audit lưu ID và metadata cần thiết. Không lưu toàn bộ instruction nếu policy không cho phép. Khi nhiều entity có thể conflict, ánh xạ lỗi theo từng trường hợp đã biết.

### 4.5 Extension mapping

Trong ví dụ dưới, hai hàm đầu thuộc Infrastructure và hàm cuối thuộc Features. Tách thành hai file để Infrastructure không tham chiếu response DTO của Features.

```csharp
public static class AgentDraftPersistenceMapping
{
    public static AgentDraft MapToDomain(this AgentDraftRow row)
        => AgentDraft.Restore(
            row.Instruction,
            row.Revision,
            row.IsEditable);

    public static void ApplyChanges(
        this AgentDraftRow row,
        AgentDraft draft)
    {
        row.Instruction = draft.Instruction;
        row.Revision = draft.Revision;
    }
}

internal static class UpdateAgentDraftMappingExtensions
{
    public static AgentDraftResponse MapToResponse(this AgentDraftRow row)
        => new(
            row.Id,
            row.Revision,
            row.Instruction);
}
```

### 4.6 Query handler và GET endpoint

```csharp
internal interface IGetAgentDraftHandler : IHandler
{
    Task<Result<AgentDraftResponse>> HandleAsync(
        Guid draftId,
        CancellationToken cancellationToken);
}

internal sealed class GetAgentDraftHandler(
    ControlDbContext dbContext,
    ICurrentProject project)
    : IGetAgentDraftHandler
{
    public async Task<Result<AgentDraftResponse>> HandleAsync(
        Guid draftId,
        CancellationToken cancellationToken)
    {
        var draft = await dbContext.AgentDrafts
            .AsNoTracking()
            .Where(x => x.OrganizationId == project.OrganizationId
                && x.ProjectId == project.ProjectId
                && x.Id == draftId)
            .Select(x => new AgentDraftResponse(
                x.Id,
                x.Revision,
                x.Instruction))
            .SingleOrDefaultAsync(cancellationToken);

        if (draft is null)
        {
            return AgentErrors.DraftNotFound(draftId);
        }

        return draft;
    }
}

public class GetAgentDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(WebApplication app)
    {
        app.MapGet(RouteConsts.GetAgentDraft, Handle)
            .RequireAuthorization(DefinitionsPolicies.ReadDraft);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid draftId,
        IGetAgentDraftHandler handler,
        CancellationToken cancellationToken)
    {
        var response = await handler.HandleAsync(draftId, cancellationToken);
        if (response.IsError)
        {
            return response.Errors.ToProblem();
        }

        return Results.Ok(response.Value);
    }
}
```

<a id="style"></a>

## 5. Quy tắc tách class, đặt tên và kiểm thử format

### 5.1 Khi nào tách

| Dấu hiệu | Hành động | Ví dụ |
|---|---|---|
| Rule phải đúng dù gọi từ HTTP, import hay publish | Chuyển vào aggregate hoặc value object | `AgentDraft.UpdateInstruction` |
| Logic thuần kiểm tra nhiều đối tượng, không có aggregate sở hữu tự nhiên | Tách domain service thuần có input/output rõ | `WorkflowGraphValidator` |
| Handler vừa đọc DB, build graph, canonicalize và tính digest | Tách compiler thuần, dùng chung codec đã có | `ManifestCompiler` |
| Một helper chỉ phục vụ một handler, không có dependency riêng | Giữ private static method cùng file | `CreateSnapshotRequest` |
| Có từ hai mapping cùng use case hoặc một mapping lồng phức tạp | Tạo `<UseCase>.Mapping.cs` và extension methods | `PublishWorkflowMappingExtensions` |
| Một mapping đơn giản | Cho phép nằm cạnh DTO hoặc trong projection | `Select(x => new AgentDraftResponse(...))` |
| Một policy dùng chung ở hai slice và có cùng lý do thay đổi | Đưa về owner chung gần nhất, test riêng | `BudgetLimitPolicy` |
| Một integration có timeout, retry, provider hoặc giao thức riêng | Đặt adapter trong Infrastructure | `CredentialReferenceResolver` |
| Handler dài hơn 60 dòng logic, class hơn 200 dòng hoặc trên 5 dependency | Cảnh báo review, kiểm tra số trách nhiệm và nhánh | Không sinh class trung gian chỉ để giảm dòng |

Không tách thành `Manager`, `Helper`, `Processor` hoặc `Service` nếu tên không diễn đạt nghiệp vụ. Không sinh interface rỗng cho mỗi class. Cặp handler interface và implementation là ngoại lệ có chủ đích theo mẫu người dùng. Mỗi class có trách nhiệm độc lập nằm trong file riêng. DTO gắn chặt endpoint có thể cùng file. Test giới hạn kích thước là cảnh báo, các vi phạm naming và format xác định được là lỗi CI.

### 5.2 Quy ước tên và khoảng trắng

| Thành phần | Quy ước |
|---|---|
| Folder | `Features/<Area>/<Verb><Object>/`, ví dụ `Features/Agents/UpdateAgentDraft/` |
| Command endpoint | `UpdateAgentDraft.Endpoint.cs` chứa `UpdateAgentDraftApiEndpoint` |
| Query endpoint | `GetAgentDraft.Endpoint.cs` chứa `GetAgentDraftEndpoint` |
| Handler | `UpdateAgentDraft.Handler.cs` chứa `IUpdateAgentDraftHandler` và `UpdateAgentDraftHandler` |
| Validator | `UpdateAgentDraft.Validator.cs` chứa `UpdateAgentDraftRequestValidator` |
| Request/response | Positional record `<UseCase>Request`, response theo resource hoặc use case |
| Shared | `Features/Shared/Routes/RouteConsts.cs` và `Features/Shared/Errors/<Module>Errors.cs` |
| Domain error | Tên theo nghiệp vụ như `AgentErrors.RevisionConflict`, không nhân đôi cùng mã lỗi |
| Async | `HandleAsync` và `CancellationToken cancellationToken` ở cuối. Static endpoint `Handle` theo mẫu |
| Test | `[Method]_[Scenario]_[ExpectedResult]`, ví dụ `HandleAsync_StaleRevision_ReturnsConflict` |

- Bốn space, LF, UTF-8, newline cuối file, không trailing whitespace. Dùng file-scoped namespace. Dùng dấu ngoặc nhọn Allman cho class, method, if, else, try và catch. Không dùng one-line guard.
- Dòng ngắn giữ nguyên khi rõ nghĩa. Constructor DI, record hoặc method có từ hai tham số khai báo thì xuống dòng sau `(` và đặt mỗi tham số một dòng. Chữ ký interface và implementation thống nhất. Khi gọi hàm ngắn có thể giữ cùng dòng. LINQ nhiều bước đặt mỗi operator trên dòng riêng.
- Đúng một dòng trống giữa hai member hoặc hai type cùng cấp, trừ nhóm khai báo do generator quản lý. Giữ câu lấy kết quả cạnh `if` kiểm tra ngay kết quả đó. Đặt một dòng trống sau khối guard trước bước kế tiếp. Không chèn dòng giữa `}` và `else`, `catch`, `finally`. Không chèn dòng trống ngay sau `{` hoặc trước `}`.
- Không tự ngắt literal, URL, SQL nhiều dòng hoặc chuỗi định danh giao thức để qua test. Ngoại lệ theo vị trí, lý do và owner. Không miễn trừ toàn project.

### 5.3 .editorconfig tối thiểu

Merge vào phạm vi C# tương ứng, không ghi đè quy ước khác của repo. Nếu root dùng quy tắc guard không braces, giới hạn override cho Control Plane và test của nó.

```ini
[*.cs]
charset = utf-8
end_of_line = lf
insert_final_newline = true
indent_style = space
indent_size = 4
trim_trailing_whitespace = true
max_line_length = 120
csharp_style_namespace_declarations = file_scoped:error
csharp_prefer_braces = true:error
csharp_new_line_before_open_brace = all
csharp_preserve_single_line_blocks = false
csharp_preserve_single_line_statements = false
dotnet_diagnostic.IDE0011.severity = error
dotnet_diagnostic.IDE0161.severity = error
dotnet_diagnostic.IDE0055.severity = error
```

### 5.4 Bộ test source bắt buộc

`dotnet format --verify-no-changes` là một bước. Dùng thêm xUnit với Roslyn để kiểm tra giới hạn cột, XML, naming và blank line. Dùng NetArchTest cho dependency assembly và kiểm tra `ProjectReference` riêng để bắt reference chưa dùng.

| Mã | Test | Kỳ vọng |
|---|---|---|
| F01 | `Inspect_InlineSummary_ReportsViolation` | Bắt summary cùng dòng, kể cả mở và nội dung cùng dòng |
| F02 | `Inspect_LongComment_ReportsLineAndColumn` | Comment 100 cột qua, 101 cột lỗi, gồm XML, block và trailing comment |
| F03 | `Inspect_UnbracedGuard_ReportsViolation` | Bắt guard thiếu braces và if một dòng |
| F04 | `Inspect_MissingBlankAfterGuard_ReportsViolation` | Bắt thiếu khoảng trống trước bước tiếp theo, không báo nhầm else/catch |
| F05 | `Inspect_MultipleParametersOnOneLine_ReportsViolation` | Bắt constructor DI, record, method và interface nhiều tham số |
| F06 | `Inspect_HandlerNameMismatch_ReportsViolation` | Folder, file, type, interface và hậu tố phải khớp |
| F07 | `Inspect_TabOrTrailingSpace_ReportsViolation` | Bắt tab thụt lề, space cuối dòng và thiếu newline cuối file |
| F08 | `Inspect_TwoIndependentHandlers_ReportsViolation` | Bắt hai implementation không liên quan. Cho phép interface đi kèm handler |
| F09 | `Inspect_UrlInsideString_DoesNotReportComment` | Chuỗi có `https://` và raw string không phải comment |
| F10 | `Inspect_ReferenceSlices_ReturnsNoViolations` | Mẫu command và query đã ghép vào source thực tế đều qua |
| F11 | `Inspect_LongCodeLine_EnforcesLimit` | Dòng code 120 cột qua, 121 cột lỗi nếu không có ngoại lệ |
| F12 | `Inspect_LargeHandler_ProducesReviewWarning` | Kích thước lớn chỉ phát cảnh báo review |
| F13 | `Inspect_AdjacentMembersWithoutBlankLine_ReportsViolation` | Bắt thiếu hoặc thừa dòng trống giữa member, tính cả attribute và XML |
| F14 | `Inspect_RawSqlInFeature_ReportsViolation` | Bắt EF raw APIs, NpgsqlCommand và ExecuteSql trong Features qua semantic model |

**Mẫu xUnit cho kiểm tra XML** — Đặt trong project Architecture.Tests. `ControlPlaneStyleInspector` là checker nội bộ cần triển khai ở P1. Test này khóa cả trường hợp cùng dòng và trường hợp xuống dòng sai một phần. Dùng thêm test biên 100 và 101 cột để kiểm tra F02 độc lập.

```csharp
[Theory]
[InlineData("/// <summary>Explains the rule.</summary>", true)]
[InlineData("/// <summary>Explains the rule.\n/// </summary>", true)]
[InlineData("/// <summary>\n/// Explains the rule.</summary>", true)]
[InlineData("/// <summary>\n/// Explains the rule.\n/// </summary>", false)]
public void Inspect_SummaryLayout_EnforcesSeparateLines(
    string documentation,
    bool expectedViolation)
{
    var source = documentation + "\npublic sealed class Example\n{\n}\n";

    var diagnostics = ControlPlaneStyleInspector.Inspect("Example.cs", source);

    Assert.Equal(expectedViolation, diagnostics.Any(x => x.Id == "F01"));
}
```

**Cách triển khai test** — Xác định root qua solution hoặc git, dùng danh sách file source thật. Tách test fixture chứa code cố tình sai thành dữ liệu test. Quét `SyntaxTree`, `SourceText.Lines`, comment trivia và XML structured trivia. Với XML kiểm tra vị trí thẻ ở ba dòng riêng, kể cả khi thẻ có khoảng trắng. Quy ước cột theo độ dài dòng C# sau chuẩn hóa indent. Báo `path(line,column) ruleId expected actual`, sắp xếp ổn định. Thêm ít nhất một case hợp lệ và một case lỗi cho mỗi rule chặn CI. Thất bại nếu danh sách source cần kiểm tra rỗng.

Loại trừ đúng `bin`, `obj`, generated code có marker và file designer/snapshot migration do công cụ sinh. Không loại toàn bộ Infrastructure. P1 chặn file mới và member đã sửa, ghi baseline lỗi cũ theo file/rule. P7 quét toàn bộ bốn module và test mới, không cho baseline tăng. Không sửa hàng loạt Execution Plane.

<a id="tests"></a>

## 6. Hạ tầng integration test dùng chung cho tất cả phase

### 6.1 Fixture và isolation

1. Dùng xUnit collection fixture tạo `PostgreSqlContainer` bằng `PostgreSqlBuilder`. Pin image theo major, extension và cấu hình production đã xác minh. Dùng cổng động, connection string từ container, chờ ready, dispose khi suite kết thúc.
2. Provision role và extension bằng tài khoản bootstrap chỉ trong container. Dùng chính artifact Migrations ngoài hai plane để tạo schema và apply grant/RLS. Gọi lại lần hai để kiểm tra no-op. Không dùng `EnsureCreated` hoặc script schema giả cho test.
3. Dùng `WebApplicationFactory<Program>` với connection string runtime non-owner. Override nguồn cấu hình trước khi DI khởi tạo. Test auth có thể thay bước xác thực token, nhưng giữ authorization policy, membership và scope binding thật. Thêm ít nhất một smoke test auth theo cơ chế tích hợp thực tế nếu có.
4. Tạo Respawner sau migration, chọn PostgreSQL adapter và allowlist schema/table có thể reset. Bảo toàn migration history, dữ liệu seed cố định và bảng bất biến có trigger chống xóa. Nếu không reset an toàn, dùng DB riêng tạo từ template đã migrate hoặc container riêng. Không vô hiệu hóa RLS/trigger trong đường đang test.
5. Với DB dùng chung, serialize collection, reset **trước** mỗi case khi không còn request chạy, rồi seed lại org A, project A1/A2, org B, actor allowed/denied. Kiểm tra connection reset lấy từ chính fixture. Không sử dụng fallback connection string môi trường. Test nâng cấp, grant và destructive fault dùng DB riêng.
6. Race test dùng hai scope DI, hai context, hai connection và barrier có timeout. Đồng bộ sau khi cả hai đọc cùng revision, trước khi ghi. Không dùng sleep để giả lập race. Xác minh kết quả qua context thứ ba. Giữ song song bên trong một test dù collection chạy tuần tự.
7. Mock provider, vault hoặc HTTP ngoài hệ thống ở boundary. Không mock SQL translation, transaction, constraint, RLS hoặc concurrency. E2E có Temporal dùng harness tương thích hiện có. Không tuyên bố đã chạy Temporal khi chỉ test admission trong PostgreSQL.
8. Dùng deterministic seed, clock có thể điều khiển và quan sát lỗi qua correlation ID. Capture log đã che thông tin. Nếu Docker không chạy, báo **BLOCKED** cho integration, tiếp tục unit/style có thể chạy và không đánh dấu phase hoàn tất.

### 6.2 Mẫu test concurrency để triển khai ở P3

Đây là contract cho fixture cần viết, không phải API có sẵn của Testcontainers. `CreateClientForEditor` trả client có scope hợp lệ. `PauseTwoWritersBeforeSaveAsync` cài interceptor chỉ cho hai request mục tiêu, tự timeout và luôn giải phóng barrier khi dispose. `ReadDraftStateAsync` dùng scope mới.

```csharp
[Fact]
public async Task HandleAsync_ConcurrentEdits_CommitsOneRevision()
{
    var draft = await fixture.SeedEditableDraftAsync();
    using var first = fixture.CreateClientForEditor();
    using var second = fixture.CreateClientForEditor();

    await using var barrier = await fixture.PauseTwoWritersBeforeSaveAsync(draft.Id);

    var firstRequest = new UpdateAgentDraftRequest(draft.Id, draft.Revision, "First");
    var secondRequest = new UpdateAgentDraftRequest(draft.Id, draft.Revision, "Second");

    var responses = await Task.WhenAll(
        first.PutAsJsonAsync(fixture.UpdateDraftUrl, firstRequest),
        second.PutAsJsonAsync(fixture.UpdateDraftUrl, secondRequest));

    using var firstResponse = responses[0];
    using var secondResponse = responses[1];

    Assert.Single(responses, x => x.StatusCode == HttpStatusCode.OK);
    Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Conflict);

    var saved = await fixture.ReadDraftStateAsync(draft.Id);

    Assert.Equal(draft.Revision + 1, saved.Revision);
    Assert.Equal(draft.AuditCount + 1, saved.AuditCount);
}
```

Khi áp dụng, dùng verb, status, DTO và route thật. Kiểm tra thêm response thắng trùng nội dung DB, response thua đúng error code và không sinh outbox phụ. Nếu writer khóa row trước khi đọc, chuyển barrier lên trước khi giành lock để tránh test tự deadlock.

### 6.3 Bộ lệnh kiểm tra

P0 thay các biến bằng đường dẫn và runner thực tế trong báo cáo. Ví dụ sau dùng .NET CLI với VSTest và trait `Phase`. Nếu repo dùng Microsoft.Testing.Platform, chọn tham số runner tương ứng. Xác minh filter thu được số test lớn hơn 0. Chạy lại toàn suite định kỳ và tại P7.

```bash
dotnet restore "$SOLUTION"
dotnet build "$SOLUTION" --no-restore --configuration Release
dotnet test "$DOMAIN_TESTS" -c Release --no-build
dotnet test "$ARCH_TESTS" -c Release --no-build
dotnet test "$PERSISTENCE_TESTS" -c Release --no-build
dotnet test "$CONTROL_TESTS" -c Release --no-build --filter "Phase=$PHASE"
dotnet test "$CONTROL_TESTS" -c Release --no-build
dotnet test "$EXECUTION_TESTS" -c Release --no-build
dotnet format "$SOLUTION" --verify-no-changes --no-restore --include "$CONTROL_DIR" "$TEST_DIR"
```

Chỉ dùng `--no-build` khi project test đã được build cùng configuration. Với suite chưa xuất hiện ở P0, ghi rõ phần thiếu rồi bổ sung theo phase. Lưu log CI và kết quả test đã lược thông tin nhạy cảm. Chạy lệnh kiểm tra pending model changes và schema verifier theo runner thật, so sánh cả RLS, function, trigger và grant ngoài model EF.


<a id="phases"></a>

## 7. Kế hoạch triển khai và integration test từng phase

Áp dụng cho P0–P7. Mỗi test dưới đây chạy trên PostgreSQL Testcontainers trừ khi ghi rõ unit, source hoặc architecture. Mỗi phase có ít nhất một kiểm thử DB quan sát hành vi thật. Dùng route tương đương nếu tên khác. Nếu tính năng chưa tồn tại, ghi bằng chứng và thay bằng case tương đương trong phạm vi hiện có. Không thêm tính năng để làm xanh test.

<a id="p0"></a>

### P0 — Khảo sát source và đóng băng hành vi

**Làm trước** — Đọc root và nested AGENTS, solution, project references, package pin, migrations, context, connection scope, Result, route registration, OpenAPI, authorization, tests và CI. Hợp nhất mục 1 đúng một lần. Nếu thiếu harness, tạo smoke fixture nhỏ nhất dùng migrator thật, tái sử dụng trong P1.

**Đầu ra** — Lập bảng `route + verb → endpoint cũ → module/slice mới → policy → bảng đọc/ghi → transaction owner → test`. Đánh dấu SQL hiện có theo mục 3.4. Ghi ví dụ response thành công và lỗi đã ẩn dữ liệu, mã lỗi, revision, manifest digest và schema fingerprint. Kiểm kê cả use case ngoài bốn nhóm ban đầu, tìm route trùng và đường ghi thứ hai.

| Test | Thiết lập, hành động và kết quả |
|---|---|
| `ReadDraft_ExistingProject_MatchesBaseline` | Seed draft bằng đường cũ, GET bằng actor hợp lệ, lưu status và JSON shape |
| `ReadDraft_ForeignProject_PreservesDenial` | Gọi cùng ID từ project khác, ghi nhận denial và response đã lọc |
| `Publish_ReferenceWorkflow_CapturesRuntimeContract` | Dùng fixture cố định hoặc artifact lịch sử đã xác minh, đọc qua reader runtime, ghi lại plan version, pin và digest |

**Gate** — Biết lệnh baseline, test đỏ có sẵn, điểm vào migrator, DB role và toàn bộ owner. Không thay đổi business code. **Rollback** — Gỡ riêng fixture và tài liệu mới nếu cần, giữ nguyên code cũ.

<a id="p1"></a>

### P1 — Nền tảng test, mapping và style

**Thực hiện** — Hoàn thiện mục 6, tạo domain/architecture/integration test project khi cần. Merge editorconfig, thêm F01–F14, kiểm tra nullability/concurrency mapping. Đối chiếu context đọc và ghi trước khi đưa handler mới vào. Tạo context ghi chỉ khi thiếu. Không tạo migration rỗng để hợp thức hóa refactor.

| Test | Kỳ vọng |
|---|---|
| `Migrate_EmptyDatabase_ProvisionsBothPlanes` | Cùng database cho phép Control đọc draft và Execution đọc fixture theo đúng role |
| `Migrate_PreviousVersion_PreservesPublishedData` | Cài mốc trước, seed dữ liệu, nâng cấp, giữ ID, revision, byte canonical và digest |
| `Migrate_SecondRun_MakesNoChanges` | History và schema fingerprint không đổi |
| `Query_ReusedConnection_DoesNotLeakScope` | Pool nhỏ buộc tái sử dụng connection, A1 → B → A2 không rò rỉ dữ liệu |
| `SaveChanges_FailedAudit_RollsBackMutation` | Fault trong audit, context mới thấy dữ liệu gốc và không có audit thành công |
| `Reset_SecondTest_PreservesHistoryAndRequiredSeeds` | Respawn hoặc DB riêng loại dữ liệu test cũ mà không làm hỏng baseline |

**Gate** — Chạy suite hai lần liên tiếp, non-owner thật, cả fresh và upgrade đều qua. Nếu chỉ có một mốc, dùng schema baseline hợp lệ từ release trước hoặc báo thiếu bằng chứng upgrade. **Rollback** — Revert fixture/cấu hình mới. Không reset DB ngoài container.

<a id="p2"></a>

### P2 — Khung module, DI và contract

**Thực hiện** — Tạo các project đích, map references theo mục 2.3, dùng lại BuildingBlocks. Dùng extension đăng ký và marker rõ ràng. Chuyển một GET nhỏ của Definitions để chứng minh toàn đường đi. Bỏ đăng ký cũ của chính route đó trong cùng changeset. Các route khác giữ nguyên cho tới phase tương ứng.

| Test | Kỳ vọng |
|---|---|
| `StartHost_FourModules_ResolvesScopedHandlers` | Host thật khởi động với migrated DB, handler internal resolve được qua interface, validator và context đúng lifetime |
| `MapEndpoints_MigratedRoute_RegistersExactlyOnce` | Đối chiếu `EndpointDataSource` theo verb, template và metadata. Gọi GET thật, response đúng dữ liệu đã seed |
| `GetAgentDraft_AnonymousOrUnauthorized_PreservesContract` | 401/403 hoặc contract cũ, không trả dữ liệu DB |
| `References_ModuleInternals_RejectsCrossModuleAccess` | Architecture test chặn dependency sai chiều và project cycle |
| `Startup_RuntimeRole_CannotApplyDdl` | Host phục vụ request mà không cần quyền DDL. Identity/snapshot nền tảng không đổi |

**Gate** — Một GET qua endpoint → handler → EF → PostgreSQL. Không duplicate registration, không đổi OpenAPI ngoài diff đã giải thích. **Rollback** — Khôi phục registration GET cũ đồng thời bỏ registration mới.

<a id="p3"></a>

### P3 — Definitions và Rich Domain đầu tiên

**Thực hiện** — Hoàn thành `UpdateAgentDraft` và `GetAgentDraft` theo mục 4. Sau đó chuyển theo từng PR nhỏ các slice create, edit, detail, search và version của Agents, Workflows, Capabilities đang có. Tách rule khỏi endpoint, giữ validator cho input và graph invariant trong Domain. Không chuyển publication writer trước P6.

| Test | Kỳ vọng |
|---|---|
| `UpdateDraft_ValidInput_PersistsAndReadsBack` | API ghi, GET qua scope mới, state, revision và audit đúng. Các field không sửa được bảo toàn |
| `UpdateDraft_InvalidOrImmutable_LeavesStateUnchanged` | Request invalid hoặc bản bất biến bị từ chối đúng nơi, không commit |
| `HandleAsync_ConcurrentEdits_CommitsOneRevision` | Hai writer, một thắng, một conflict, audit đúng một lần |
| `CreateDraft_ConcurrentDuplicate_EnforcesBusinessKey` | Unique constraint hoặc idempotency baseline xử lý đúng, không có bản trùng |
| `UpdateGraph_DanglingReference_RejectsEntireChange` | Graph sai theo compiler hiện có bị từ chối, draft cũ nguyên vẹn |
| `SearchDrafts_EqualSortKeys_ReturnsStablePages` | Không trùng hoặc mất ID trên dữ liệu tĩnh, đúng scope và không N+1 |
| `UpdateDraft_ForeignScope_CannotChangeRow` | Cả GET và mutation bị giới hạn, row project khác không đổi |

**Unit test** — State transition hợp lệ và bất hợp lệ, expected revision cũ, no-op, graph rule, rehydrate rồi serialize không mất dữ liệu. **Gate** — Mọi action Definitions đã được đối soát theo P0, không còn ghi tay ngoài owner và SQL ngoại lệ đã ghi nhận. **Rollback** — Chuyển lại từng route, binary cũ vẫn đọc được state mới.

<a id="p4"></a>

### P4 — Resources và dữ liệu nhạy cảm

**Thực hiện** — Chuyển model catalog, version, connections, credential reference, MCP registry và knowledge metadata nếu có. Tách quyền sử dụng sang evaluator của Governance qua contract hiện hữu hoặc adapter chuyển tiếp. Giữ ID, reference format, scope và secret resolution. Không gọi provider trong transaction.

| Test | Kỳ vọng |
|---|---|
| `CreateModelVersion_NewVersion_PreservesPinnedVersion` | Tạo bản mới, reader cũ vẫn đọc đúng bytes và hash của bản đã pin |
| `GetConnection_SecretReference_ReturnsRedactedResponse` | Canary secret không xuất hiện trong HTTP, log, audit hay manifest |
| `BindConnection_ForeignProject_DeniesBinding` | ID hợp lệ của project khác không dùng được, không ghi binding |
| `ListModels_RevokedEntitlement_ExcludesResource` | Đổi grant thật trong DB, đọc lại bằng request mới, quyền cũ không còn |
| `DisableConnection_ExistingReference_PreservesHistory` | Giữ lịch sử và áp dụng đúng policy cho sử dụng mới |

**Gate** — Contracts chỉ trả metadata được phép. So sánh response và query count với P0. **Rollback** — Chuyển lại endpoint/adapter, không rotate hay xóa credential trong refactor.

<a id="p5"></a>

### P5 — Governance, quyền live và budget

**Thực hiện** — Chuyển policy version, membership, grant, budget cấu hình, project settings. Domain giữ invariant của cấu hình. Kiểm tra quyền qua nguồn live. Giữ nguyên lock order, scope và service sở hữu lệnh thay đổi giới hạn. Không sao chép ledger sang module.

| Test | Kỳ vọng |
|---|---|
| `RevokeGrant_ExistingSession_DeniesNextOperation` | Request đầu được phép. Revoke đã commit. Request kế tiếp cùng principal bị từ chối |
| `UpdatePolicy_StaleRevision_ReturnsConflict` | Chỉ một bản thắng, không mất thay đổi của người khác |
| `LowerLimit_ConcurrentReservation_PreservesBudgetInvariant` | Dùng writer đặt chỗ thật cùng giao dịch đổi cap, kiểm tra invariant và thứ tự lock đã chốt ở P0 |
| `ProvisionProject_SecondWriteFails_RollsBackDirectory` | Không còn project nửa chừng hoặc settings mồ côi |
| `ProvisionProject_DefaultsApplied_CreatesSettingsOnce` | Trigger hoặc owner cũ tạo đúng một settings row |
| `ChangeGrant_AuditFailure_RevertsPermission` | Rollback cả thay đổi quyền và audit theo contract |

**Gate** — Test được cấp quyền, từ chối, thu hồi và concurrency bằng runtime role thật. **Rollback** — Đổi lại code path, không khôi phục grant đã bị thu hồi hoặc ghi ngược ledger.

<a id="p6"></a>

### P6 — Deployment, publication và ranh giới Execution Plane

**Ví dụ xuyên suốt để đối chiếu P3–P6** — Với fixture giả định, project A1 có draft workflow hoàn tiền revision 7, một agent v3, model v2 và policy v4. P3 sửa draft lên revision 8. P4 cho phép chọn model v2 có quyền truy cập. P5 cấp quyền publish cho actor A1. P6 publish đúng revision 8 và pin model v2. Sửa draft lên revision 9 hoặc tạo model v3 sau đó không được làm thay đổi bytes và pins của bản đã publish. Khi thu hồi quyền chạy, admission mới phải tuân theo quyền live. Dùng fixture tương đương có sẵn nếu checkout dùng tên khác.

**Luồng publish bắt buộc**

1. Đọc snapshot của draft và dependency qua contract, lấy scope, revision, version và hash. Build graph bằng compiler dùng chung. Từ chối dependency thiếu, sai scope, graph sai và capability không được phép theo baseline.
2. Pin version cụ thể. Giữ serializer, canonical bytes, node pin, plan version và digest đang tương thích. Có thể compile trước transaction để giảm thời gian lock.
3. Trong transaction của publication owner, kiểm tra lại live grant, revision và dependency có thể thay đổi. Dùng lock hoặc conditional write có hiệu lực đến commit. Chỉ đọc lại một lần ở isolation mặc định chưa ngăn được thay đổi ngay sau khi đọc.
4. Ghi immutable snapshot, manifest, deployment, trạng thái draft và audit/outbox **theo đúng contract hiện tại** bằng một transaction. Nếu owner khác cần tham gia, truyền transaction qua cơ chế hạ tầng hiện hữu, không lộ EF qua business contracts. Nếu không thể enlist, giữ nguyên writer nguyên tử cũ và chuyển adapter trước. Không ghép hai commit độc lập rồi hy vọng retry sửa được.
5. Chỉ trả thành công khi commit xong. Request lặp cùng idempotency key và fingerprint trả kết quả cũ theo baseline. Cùng key khác nội dung phải bị từ chối nếu contract hỗ trợ idempotency. Không tự thêm key vào public API.
6. Admission là nghiệp vụ riêng. Endpoint gọi owner hiện hữu để ghi run, input và durable start command. Dispatch tới Temporal diễn ra sau commit. Không tạo start command chỉ vì một workflow vừa publish.

| Test | Kỳ vọng |
|---|---|
| `Publish_ValidWorkflow_RuntimeReadsExactPins` | Dừng host Control, dùng scope runtime độc lập đọc deployment bằng reader thật, đối chiếu từng pin và digest |
| `Publish_ChangedDraftDuringCompile_RejectsStaleSnapshot` | Barrier ở giữa compile và commit, sửa draft, bản cũ không được publish nhầm |
| `Publish_GrantRevokedBeforeCommit_DeniesPublication` | Revoke thắng trước bước khóa và kiểm tra cuối, không còn artifact publish mới |
| `Publish_FailureAfterSnapshot_RollsBackAllWrites` | Fault có kiểm soát giữa các ghi, kiểm DB qua connection mới, không còn bản publish dở |
| `Publish_ConcurrentRetry_DoesNotDuplicateRelease` | Theo idempotency contract cũ, giữ một release hợp lệ và không nhân đôi audit/outbox |
| `ReadManifest_TamperedDigest_FailsClosed` | Fixture dữ liệu hỏng tách biệt, reader từ chối, không thay đổi constraint của DB thật |
| `AdmitRun_ValidDeployment_CreatesSingleStartCommand` | Run, input và start outbox đồng bộ, request lặp không sinh thêm lệnh |
| `AdmitRun_FailedStartInsert_LeavesNoRun` | Fault trước commit, không có run hoặc input mồ côi |

**Gate** — Kiểm tra artifact cũ với reader mới và artifact mới với reader hiện hành. Nếu baseline dùng `dag-v5`, `PublishedCatalog`, `PostgresRunStore.AdmitDynamicAsync` hoặc `sequence_no=0`, khóa hành vi này trong test trước khi đổi adapter. **Rollback** — Quay lại compiler/adapter tương thích, giữ các bản đã publish và các run đang chạy.

<a id="p7"></a>

### P7 — Chuyển hẳn, kiểm chứng và dọn dẹp

**Thực hiện** — So bảng P0 với route thực tế. Gỡ registration, handler, adapter tạm và package thừa khi không còn caller. Kiểm tra DI scan, reflection, OpenAPI operation ID, SDK và background job trước khi xóa. Không sửa tên persisted type, queue, history hoặc policy chỉ để làm sạch code.

| Test | Kỳ vọng |
|---|---|
| `Upgrade_PopulatedBaseline_PreservesBothPlanes` | Migrate từ DB cũ có draft, deployment, run, ledger và outbox, kiểm tra ID, hash, quyền và các quan hệ |
| `Workflow_CreateToAdmission_SucceedsAcrossModules` | Tạo draft → bind resource → cấp quyền → publish → admit → runtime đọc được |
| `Runtime_ControlHostStopped_LoadsPublishedWorkflow` | Runtime dùng shared Data và artifact đã publish mà không gọi Control API |
| `Rollback_PreviousBinary_ReadsNewData` | Binary trước hoặc harness tương thích đọc dữ liệu sau chuyển đổi trong DB tách biệt |
| `Contract_AllRoutes_MatchesApprovedBaseline` | Verb, template, status, JSON, auth, error code và OpenAPI khớp, không trùng route |
| `Execution_ExistingRun_ContinuesAfterCutover` | Chạy test tiếp tục run bằng harness thật nếu baseline có Temporal. Báo riêng nếu thiếu môi trường |

**Gate** — Toàn bộ domain, architecture, style, integration, persistence và Execution regression đều có kết quả. So sánh query count, thời gian phản hồi và lỗi với baseline trên cùng dữ liệu. Giải thích mọi chênh lệch. **Rollback** — Diễn tập bằng database tạm, chuyển binary tương thích trước. Không dùng destructive down migration hoặc replay side effect.

<a id="prompts"></a>

## 8. Prompt độc lập cho từng phase

Mỗi prompt yêu cầu Codex tự triển khai và test trong repo. Nếu chỉ đính kèm tài liệu, thay đường dẫn bằng tên tài liệu đính kèm. Đưa kết quả mỗi phase vào báo cáo PR hoặc nhật ký theo quy ước repo, gồm commit gốc, phạm vi, test count, lệnh, lý do SQL, rủi ro, rollback và phần chưa xác minh.

<a id="prompt-p0"></a>

### Prompt P0

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md và AGENTS.md có hiệu lực.
Chỉ thực hiện P0. Hợp nhất block mục 1 vào AGENTS.md cục bộ của Control Plane đúng một lần.
Kiểm kê project, routes, policies, Result, DI, DbContext, schema, migrations, SQL và transaction.
Lập ma trận chuyển đổi từng endpoint, ghi owner, test, runtime contract và đường rollback.
Tạo hoặc dùng lại smoke fixture PostgreSQL Testcontainers, chạy characterization tests ở P0.
Giữ nguyên business logic. Ghi các path thật và lệnh chính xác để P1 dùng lại.
Báo kết quả thật, test chưa chạy, chênh lệch giữa source và spec. Không triển khai P1.
```

<a id="prompt-p1"></a>

### Prompt P1

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md, mục 1, AGENTS.md và báo cáo P0.
Chỉ thực hiện P1. Giữ Data/Migrations ngoài hai plane và giữ một migration authority.
Triển khai fixture mục 6 bằng PostgreSQL Testcontainers, runtime non-owner, Respawn an toàn,
migration thật, WebApplicationFactory và seed nhiều scope. Test fresh, upgrade, rerun, RLS, rollback.
Thêm .editorconfig có phạm vi, Roslyn F01–F14 với test âm/dương và architecture tests.
Kiểm tra mapping parity, giữ read-only guard và chỉ thêm context ghi nếu thiếu.
Chạy lại P0 và suite P1 hai lần, build và format. Ghi test count, baseline lỗi, rollback.
Không tạo migration khi schema không đổi. Không triển khai P2.
```

<a id="prompt-p2"></a>

### Prompt P2

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md, mục 1, AGENTS.md và báo cáo P0–P1.
Chỉ thực hiện P2 theo dependency matrix mục 2. Dựng bốn module với Domain, Features,
Infrastructure, dùng chung ControlPlane.Contracts, Data và Migrations hiện có.
Đăng ký AddXModule, scan handler internal theo interface, validator và endpoint đúng một lần.
Chuyển một GET draft theo mẫu mục 4. Xóa registration cũ của GET đó trong cùng thay đổi.
Chạy host với PostgreSQL Testcontainers, kiểm tra route, DI, scoped lifetime, auth và OpenAPI.
Chạy build, architecture, format, P0–P2. Báo project graph, diff hợp đồng, test và rollback.
Không triển khai hàng loạt command.
```

<a id="prompt-p3"></a>

### Prompt P3

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md, mục 1, AGENTS.md và báo cáo P2.
Chỉ thực hiện P3. Hoàn thiện UpdateAgentDraft và GetAgentDraft làm reference slice theo mục 4.
Dùng Rich Domain, Result hiện hữu, DbContext trực tiếp, EF Core cho đọc và ghi, không repository.
Giữ scope, audit, original concurrency token, version và JSON hiện tại. Chuyển các slice
Definitions còn lại theo inventory, từng nhóm use case có test trước khi gỡ code cũ.
Triển khai test PostgreSQL P3, gồm race hai writer từ hai scope bằng barrier và kiểm tra audit.
Chạy unit domain, style, migration regression, build và P0–P3. Báo SQL ngoại lệ và rollback.
Giữ publication writer hiện hành.
```

<a id="prompt-p4"></a>

### Prompt P4

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md, mục 1, AGENTS.md và báo cáo P3.
Chỉ thực hiện P4. Chuyển model catalog, connections, MCP registry và metadata hiện có
sang Resources theo VSA. Không copy credential hoặc thêm tính năng mới.
Giữ immutable pins, quyền live và quy ước secret reference. Dùng EF trực tiếp cho cả hai path.
Bổ sung test PostgreSQL cho thay version, cross-project binding, revoke và canary secret.
Kiểm tra HTTP, audit, logs và manifest không lộ canary. Chạy lại P0–P4, style và build.
Báo route đã chuyển, query count, adapter tạm, test, ngoại lệ SQL và rollback.
```

<a id="prompt-p5"></a>

### Prompt P5

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md, mục 1, AGENTS.md và báo cáo P4.
Chỉ thực hiện P5. Chuyển Governance theo inventory, giữ quyền live, audit và lock order.
Đưa invariant cấu hình vào domain. Handler dùng Result, EF và DbContext trực tiếp.
Giữ ownership của admission settings, reservation, spent và ledger. Không viết lại worker SQL.
Chạy Testcontainers với role thật cho revoke, stale revision, concurrent cap/reservation,
provisioning atomicity, trigger tạo đúng một lần và rollback khi audit lỗi.
Chạy build, style, architecture và P0–P5. Báo transaction owner, SQL ngoại lệ và rollback.
```

<a id="prompt-p6"></a>

### Prompt P6

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md, mục 1, AGENTS.md và báo cáo P5.
Chỉ thực hiện P6. Chuyển Deployment theo luồng publish mục 7, dùng lại compiler, codec và writer.
Pin version, bảo vệ bước kiểm tra cuối trước commit. Chứng minh toàn bộ ghi publication
nằm trong một transaction. Giữ admission là lệnh riêng của execution owner.
Test PostgreSQL bằng fault injection, concurrent retries, revoke, stale snapshot và sai digest.
Tắt Control host rồi đọc manifest bằng runtime thật. Test admission và outbox riêng.
Chạy build, format, P0–P6 và Execution regression. Báo bằng chứng rollback, pin và digest.
Không đổi workflow history, queue hoặc runtime behavior để vượt test.
```

<a id="prompt-p7"></a>

### Prompt P7

```text
Đọc docs/refactoring/WIONAGENT-CONTROL-PLANE-REFACTOR.md, mục 1, AGENTS.md và báo cáo P0–P6.
Chỉ thực hiện P7. Đối soát mọi route, module owner, contracts và transaction với ma trận P0.
Gỡ registration và code cũ đã chứng minh không có caller. Không xóa migration đã áp dụng.
Chạy toàn bộ build, format, F01–F14, NetArchTest, domain, Testcontainers fresh/upgrade,
E2E bốn module, runtime độc lập và kiểm thử rollback trên DB tạm. Ghi rõ coverage Temporal.
Báo số test pass/fail/skip theo suite, các khác biệt, SQL còn giữ, rủi ro và rollback.
Chỉ đánh dấu hoàn tất khi có bằng chứng cho các gate mục 9. Không deploy thật.
```

<a id="acceptance"></a>

## 9. Biên bản nghiệm thu

| Tiêu chí | Bằng chứng cần gắn vào báo cáo |
|---|---|
| Bốn module, mỗi module ba project, một API host | Project graph, test dependency và DI |
| VSA, Rich Domain, Result, direct DbContext | Một command và một query thực tế, unit test invariant, không có repository mới |
| EF Core cho cả hai đường dữ liệu | Danh mục SQL ngoại lệ có test hoặc xác nhận không có ngoại lệ mới |
| Data và Migrations dùng chung | Snapshot/history, schema diff, fresh install, upgrade, migrate lần hai |
| Contract tương thích | Ma trận P0/P7, OpenAPI diff, authorization và lỗi |
| Không mất dữ liệu | Concurrency, transaction rollback, audit, RLS, idempotency và secret tests |
| Runtime độc lập | Reader thật đọc manifest cũ/mới khi Control host đã tắt, admission/outbox đã đối soát |
| Format và maintainability | Format check, F01–F14, danh sách warning tách class và quyết định review |
| Khả năng quay lui | Kết quả rehearsal trên DB tạm, phạm vi tương thích, dữ liệu được giữ |
| Chất lượng bằng chứng | Commit, SDK, PostgreSQL image, lệnh, số pass/fail/skip, thời gian, log đã che dữ liệu |

**Mẫu báo cáo cuối mỗi phase**

```text
Phase / commit / phạm vi
Trạng thái PASS | FAIL | BLOCKED
Route và file đã chuyển
Quyết định domain, owner dữ liệu và transaction
Schema diff và lý do giữ từng raw SQL
Lệnh đã chạy, số pass / fail / skip theo suite
Kết quả test âm, race và rollback liên quan
Phần chưa xác minh, rủi ro và cách quay lui
Điều kiện còn thiếu để bắt đầu phase tiếp theo
```

## 10. Tài liệu đối chiếu

**WionAgent** — Đối chiếu các quyết định với `WionAgent_Database_Migration_Persistence_Refactor_Spec.md` về shared persistence, `WionAgent_v2.3_ExecutionWorkers_DeclarativeTasks_Refactor_Spec.md` về authoring và registry, `WIONAGENT-EXECUTION-PLANE-REFACTOR.md` và `onboarding.md` về publication, admission, quyền và runtime. Các tên lịch sử trong tài liệu này là điểm dò. Checkout thực tế quyết định tên và hợp đồng đang sử dụng.

**Quy ước ưu tiên** — Yêu cầu hiện tại chuyển command Control Plane sang EF Core. Mẫu Shipment quyết định việc giữ handler interface, braces và cách chia dòng. Mẫu Marketplace chỉ hướng dẫn phong cách. Ngưỡng 100/120 cột, 60/200 dòng và 5 dependency là đề xuất review của kế hoạch này.

**Tài liệu kỹ thuật**

- [EF Core và transaction dùng chung](https://learn.microsoft.com/en-us/ef/core/saving/transactions)
- [EF Core và optimistic concurrency](https://learn.microsoft.com/en-us/ef/core/saving/concurrency)
- [EF Core và project migration riêng](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/projects)
- [Testcontainers for .NET và PostgreSQL](https://dotnet.testcontainers.org/modules/postgres/)
- [Respawn và cấu hình reset database](https://github.com/jbogard/Respawn)
- [dotnet format và verify-no-changes](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-format)
- [Codex và AGENTS.md](https://developers.openai.com/codex/guides/agents-md/)
