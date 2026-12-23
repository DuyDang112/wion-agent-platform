# Kế hoạch refactor Workflow Planning và Execution Runtime

Mục tiêu là chạy và test độc lập Identity Plane, Control Plane và Execution Plane, đồng thời có một Compose ở root để chạy toàn bộ hệ thống. Tách nền tảng chạy/test trước để mỗi thay đổi runtime sau đó có suite kiểm chứng riêng. Phần runtime giảm round-trip PostgreSQL, dùng Temporal SDK cho điều phối bền vững và scale Agent, Task và Workflow Control độc lập. Workflow Worker điều phối plan, còn Durable Dispatch giao lệnh từ outbox. Hai process này có thể chạy chung một deployment ở giai đoạn đầu.

## Kiến trúc đích

```mermaid
flowchart LR
    API[Control Plane API] -->|Publish qua Workflow.Planning| Catalog[(PostgreSQL published plans)]
    API -->|Commit run state và command cùng transaction| DB[(PostgreSQL run state và outbox)]
    API -->|Đọc status, steps và output| DB
    subgraph Control[Workflow Control deployment]
        Dispatch[DurableDispatch.Worker]
        Workflow[Execution.Workflow.Worker]
    end
    DB -->|Claim start, approval hoặc cancel| Dispatch
    Dispatch -->|ACK, retry và terminal projection| DB
    Dispatch -->|Start, Signal, Update hoặc Cancel| Temporal[Temporal Service]
    Temporal <-->|Workflow tasks và control activities| Workflow
    Workflow -.->|Control activity tải pinned plan| Catalog
    Temporal -->|Task activity queue| Task[Task Worker]
    Temporal -->|Agent activity queue| Agent[Agent Worker]
```

- **Start** — Control Plane xác thực admission rồi commit run, input artifact và `start` outbox trong một transaction. HTTP `202` xác nhận admission đã commit. Dispatcher claim `start`, dùng stable Workflow ID để gọi Temporal Service, rồi ACK lease. Temporal giao workflow task cho control poller, và workflow schedule các activity qua Temporal SDK. [Admission write](../../src/ExecutionPlane/Runtime.Infrastructure/Admission/PostgresRunStore.cs#L79) · [Dispatcher](../../src/ExecutionPlane/Workers/DurableDispatch.Worker/DurableDispatchService.cs#L55) · [Temporal start](../../src/ExecutionPlane/Runtime.Temporal/Dispatch/TemporalWorkflowEngine.cs#L15)
- **Approval và cancel** — Operator command commit trạng thái nghiệp vụ và outbox cùng transaction. Dispatcher chuyển approval thành Signal/Update để đánh thức workflow đã chạy, hoặc gửi yêu cầu cancel tới đúng execution. Approval resolve activity đọc quyết định đã commit. Timer và các bước tiếp theo do workflow điều phối qua Temporal. [Approval command](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Approvals/ApprovalCommandStore.cs#L49) · [Cancel command](../../src/ExecutionPlane/Runtime.Infrastructure/Admission/PostgresRunStore.Lifecycle.cs#L32) · [Approval wait](../../src/ExecutionPlane/Runtime.Temporal/Workflows/ApprovalWait.cs)
- **Đọc run và xử lý trong activity** — Các API GET đọc scoped projection. Activity ghi artifacts, step receipts và ledger qua transaction của chính boundary đó. Outbox mang các command từ Control Plane cần giao sang Temporal. [Run endpoints](../../src/ControlPlane/ControlPlane.Api/Features/Runs/RunEndpoints.cs#L30)

### Đổi `Workflow.Compiler` thành `Workflow.Planning`

`Planning` là tên project và namespace dùng chung. `Compiler` vẫn mô tả đúng lớp biến definition thành plan tại publish. Control Plane gọi compiler sau khi resolve các version được phép. Execution Plane dùng các quy tắc thuần để kiểm tra plan và task pin đã publish, rồi đưa plan cho runner. Compiler và validator nhận dữ liệu đã resolve. Catalog, grant, credential và transaction thuộc caller tương ứng. Đây là phần mở rộng trực tiếp của cấu trúc task đã hợp nhất. [Authoring compiler](../../src/ControlPlane/ControlPlane.Api/Features/Authoring/AuthoringCompiler.cs) · [Published catalog](../../src/ExecutionPlane/Runtime.Infrastructure/Publication/PublishedCatalog.cs) · [Unified task contract](../V2.3.md#authoring-and-execution)

| Thành phần | Trách nhiệm |
| --- | --- |
| `Workflow.Definitions` | DTO của YAML/SDK, `CompiledWorkflowPlan`, canonical encoding, `TaskKind` và versioned payloads. |
| `Workflow.Serialization` | Parse YAML thành DTO đã định kiểu. |
| `Workflow.Planning.Workflows` | `WorkflowPlanCompiler` tạo plan. `WorkflowPlanValidator` kiểm tra format/version, node shape và pin nhất quán từ dữ liệu đã tải. |
| `Workflow.Planning.Tasks` | `TaskDefinitionCompiler` chuẩn hóa task DSL và pin operation/connection đã resolve. `TaskCapabilityValidator` kiểm tra canonical spec và xác định `TaskKind` cho cả publisher lẫn runtime. |
| `Runtime.Temporal` | Chạy plan qua workflow class đã đăng ký, sở hữu sequencing, activity scheduling, fan-out/fan-in, timer, signal/update và cancellation. |
| `Runtime.Infrastructure` | Bind lease và scope, xác minh quyền live, truy xuất artifacts, ghi receipt, kiểm tra điều kiện chấp nhận kết quả, audit và ledger. |

`node.type` chọn hành vi trong graph và activity route. `TaskKind` đã pin chọn executor bên trong một task activity. `HandlerKey` chọn adapter đã đăng ký trong executor hoặc tool gateway. Ví dụ `type: task` + `TaskKind.Http` đi qua task activity rồi mới chọn HTTP adapter, còn `type: switch` chỉ chọn cạnh dựa trên dữ liệu đã xác minh. [Workflow mẫu](../../examples/declarative-refund/review-workflow.yaml) · [Activity routes](../../src/ExecutionPlane/Runtime.Abstractions/Workflows/DynamicExecution.cs)

`Workflow.Planning` chỉ reference `Workflow.Definitions`. `Runtime.Temporal` nhận plan qua runtime contracts. Các worker projects là composition roots. Plan chứa metadata và reference cần cho execution. Raw JSON artifacts, prompt và secret nằm ở activity/storage boundary. Một workflow class dùng chung cho các definition publish qua API cho phép tận dụng Temporal SDK với cùng worker binary. [Temporal Workflow Definition](https://docs.temporal.io/workflow-definition) · [Temporal .NET Workflow API](https://dotnet.temporal.io/api/Temporalio.Workflows.Workflow.html)

### Trách nhiệm các interface

| Interface | Caller và trách nhiệm |
| --- | --- |
| `IWorkflowEngine` | Cổng cho dispatcher/start, notification và các thao tác với engine. Temporal adapter triển khai cổng này. |
| `IRunActivityAuthorizer` | Activity adapter bind project, credential, workflow/queue và attempt fence. Store kiểm tra lại lease và quyền live tại các điểm I/O và release. |
| `ITaskRuntime` | Entry point của task activity sau prepare. Kiểm tra binding của `PreparedTask`, chọn đúng executor theo `TaskKind` và chuyển kết quả sang vòng đời step. |
| `ITaskExecutor` | Thực thi một kind từ task pin và input của attempt hiện tại. Pure/custom trả output đã kiểm tra để journal lưu. Executor của tool chuyển yêu cầu sang `IToolInvoker` và đọc kết quả theo receipt. |
| `IToolInvoker` | Cổng chung cho task và function read-only trong agent. Sở hữu handler resolution, action identity, live authorization, dispatch claim, confirmation và outcome mơ hồ. HTTP/MCP adapters nội bộ dựng request và thực hiện transport. |
| `IAgentRuntime` và `IModelGateway` | `IAgentRuntime` chạy MAF pipeline, guardrails và bounded tool function. `IModelGateway` sở hữu metered model slots, send permit, receipts và accounting. |
| `IRunJsonArtifacts` | Scoped read/write artifact cho các caller cần cổng lưu trữ. Journal và receipt store tiếp tục dùng chung các primitive ghi artifact trong transaction của mình. |

`PreparedTask` được dựng trong đường prepare có lease, từ node trong manifest, exact capability pin, artifact ref và JSON đã xác minh. Giá trị này gắn với một activity attempt và chỉ đi qua các lời gọi nội bộ. Gateway/store tiếp tục đối chiếu scope, pin và prepared artifact ref với dữ liệu có thẩm quyền tại claim và completion. `StepExecutionPipeline` quản lý vòng đời step cho task, agent và switch, còn `TaskRuntime` chỉ quản lý dispatch theo kind. [Task runtime hiện tại](../../src/ExecutionPlane/Runtime.Tasks/Execution/TaskRuntime.cs) · [Step lifecycle](../../src/ExecutionPlane/Runtime.Core/Execution/StepExecutionPipeline.cs) · [Tool receipts](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/ToolCallStore.cs)

### Thư mục đích

Chuyển file theo phase sở hữu chức năng để diff dễ review. Cây dưới đây liệt kê các khu vực liên quan tới refactor.

```text
compose.yaml                       full stack, compose từ hạ tầng và ba plane
compose.infrastructure.yaml        PostgreSQL, Temporal và các job hạ tầng dùng chung
tests/                             chỉ E2E nhiều plane, smoke xuyên hệ thống và runner
  WionAgent.Execution.E2E.Tests/   giữ tên suite trong đợt di chuyển, chạy qua API thật
  run-e2e.sh                       khởi động full stack test và chạy E2E
src/
  Workflow/
    tests/WionAgent.Workflow.UnitTests/  compiler, plan, schema và serialization
    Workflow.Definitions/
      Model/                     WorkflowDefinition, CapabilityDefinition
      Plans/                     CompiledWorkflowPlan và canonical format
      Tasks/                     TaskDefinition, TaskKind, TaskSpec
    Workflow.Serialization/      YAML readers
    Workflow.Planning/
      Workflows/                 compiler và plan, graph, parallel validation
      Tasks/                     task compiler, canonical kind, HTTP binding rules
      Agents/                    agent profile validation dùng khi lập plan
  ControlPlane/
    README.md, architecture.md, AGENTS.md
    compose.control.plane.yaml
    tests/                         test API, authoring, policy, outbox và console
    ControlPlane.Api/
      Features/
        Authoring/               resolve dependencies và publish workflow
        TaskRegistry/            resolve operation, compile và publish task
  IdentityPlane/
    README.md, architecture.md, AGENTS.md
    compose.identity.plane.yaml
    tests/                         test OpenIddict, Identity DB và console
    Identity.Api/                 protocol, administration và Identity migrations
    Identity.Web/                 Identity Console
  ExecutionPlane/
    README.md, architecture.md, AGENTS.md
    compose.execution.plane.yaml
    tests/                         runtime unit và worker/dispatcher integration
    Runtime.Abstractions/
      Execution/                 scope, identity, activity lease, step results
      Workflows/                 IWorkflowEngine, workflow start/handle/signal
      Tasks/                     PreparedTask, ITaskRuntime, ITaskExecutor
      Tools/                     IToolInvoker, tool request/result/receipt
      Agents/                    IAgentRuntime và context contracts
      Models/                    IModelGateway và model call contracts
    Runtime.Tasks/
      Execution/                 TaskRuntime và TaskExecutorRegistry
      Executors/                 deterministic và tool-backed executors
      Rules/                     deterministic evaluator
    Runtime.Temporal/
      Workflows/                 workflow runner và message handlers
      Activities/                ActivityScope và attempt binding
      Hosting/                   shared pollers và lifecycle
    Runtime.Infrastructure/
      Authorization/             live scope, worker credential và project policy
      Publication/               published plans, catalog và immutable cache
      Steps/                     prepare, journal, readiness và finalizer
      Workflows/Control/         switch và artifact projection cho map/join
      Workflows/Approvals/       durable gate và operator command
      Tasks/                     task pins và grants
      Tools/
        Invocation/              tool gateway và adapter resolution
        Connectors/HTTP/         operation resolver, binder và sender
        Connectors/Mcp/          MCP adapter, protocol và registry integration
        Policy/                  mutation authorization
        Persistence/             claim, receipt và reconciliation
      Artifacts/                 encrypted scoped persistence
      FinOps/                    budget, ledger và model receipts
    Runtime.MAF/                 agent pipeline và ModelGateway
    Workers/
      Execution.Agent.Worker/   agent activity và MAF composition
      Execution.Task.Worker/    task activity và TaskKind adapters
      Execution.Workflow.Worker/ workflow/control activity composition
      DurableDispatch.Worker/   outbox delivery và terminal projection
  Persistence/
    tests/                         platform migrations, RLS và scoped persistence
    Database.Migrations/          deployment job cho platform schema
```

Mỗi plane có README ghi cách build, cấu hình, chạy, test và dừng riêng. `architecture.md` ghi trách nhiệm, contract với plane khác, data ownership và dependency lúc chạy. Dùng tên `AGENTS.md` theo quy ước agent hiện có để giữ hướng dẫn theo phạm vi thư mục. Root `AGENTS.md` giữ invariant dùng chung và cập nhật quy tắc vị trí test cùng lúc với việc di chuyển suite. Root `tests/` dành cho E2E xuyên plane. Solution, build config, tài liệu và thư viện dùng chung vẫn có vị trí cấp repo của chúng.

### Chạy riêng từng plane và chạy toàn bộ

| Plane | Dependency khi chạy riêng | Boundary cần kiểm chứng |
| --- | --- | --- |
| Identity | PostgreSQL với Identity database/roles riêng. Identity Compose chạy `Identity.Api --migrate` rồi `--provision` trước service. | Discovery, login, token, refresh/revocation, user/client administration và Identity Console chạy với Identity DB. |
| Control | Platform PostgreSQL đã migrate, bootstrap deployment và API/console của Control. Dùng auth `local` hiện có cho môi trường test riêng; full stack dùng Identity thật qua OIDC/introspection. | Validate/publish/admit qua HTTP API chạy được khi Temporal và các worker tắt. Admission trả `202` sau khi commit run, input artifact và `start` outbox. Approval/cancel ghi command theo contract. |
| Execution | Platform PostgreSQL đã migrate, Temporal namespace và worker credentials đã provision. Suite độc lập pre-seed một published deployment, exact grants và admitted run bằng fixture dùng publisher và admission store hiện có. | Dispatcher claim command, start Temporal và worker thực thi plan với mock/model hoặc connector synthetic. Fixture chạy ngoài host và chỉ provision dữ liệu ở test/demo. |

“Chạy riêng” nghĩa là từng plane chạy với dependency hạ tầng của mình trong lúc process của hai plane kia tắt. Ranh giới production vẫn là verified identity → Control Plane → PostgreSQL outbox → Execution Plane. Fixture độc lập dùng cơ chế bootstrap và store hiện có. Lệnh nghiệp vụ cho full stack đi qua API. Control và Execution dùng chung platform database contract với scoped roles riêng. Identity giữ database và EF migration history riêng. [Control API hiện tại](../../src/ControlPlane/ControlPlane.Api/Program.cs) · [Execution fixture hiện tại](../../src/ExecutionPlane/tests/Shared/ExecutionFixture.cs) · [Database ownership](../WIONAGENT.md#10-postgresql-deployment-and-upgrade)

1. `compose.infrastructure.yaml` là nguồn khai báo PostgreSQL, platform roles, logical databases, Temporal schema/namespace và platform `Database.Migrations` job. PostgreSQL dùng logical databases/roles riêng cho platform, Identity và Temporal. Identity schema migration thuộc Identity Compose. Control bootstrap và Execution test fixture sở hữu phần seed tương ứng.
2. Khi chạy riêng, khởi động Compose hạ tầng trước, rồi Compose của đúng plane với cùng project name để dùng chung network và service DNS. Identity/Control có thể chạy chỉ với nhóm service PostgreSQL và các job DB tương ứng. Mỗi test run dùng project name, volumes và dữ liệu riêng. Dùng endpoints nội bộ hoặc cấp host port riêng khi runner cần truy cập từ ngoài network. Plane dừng theo service scope của mình; runner test dọn đúng stack mà nó đã tạo. [Compose project names](https://docs.docker.com/compose/how-tos/project-name/)
3. Root `compose.yaml` `include` hạ tầng và ba Compose của plane. Full stack chọn OIDC thật và mock model mặc định cho local demo. Dùng overlay full-stack cho cấu hình kết nối giữa các plane, cùng một service definition. Root chạy Identity API/console, Control API/console và bốn execution processes; ERP/connector demo đặc thù ở cấu hình ví dụ hoặc profile riêng. [Compose include](https://docs.docker.com/reference/compose-file/include/) · [Cấu hình Identity và ERP hiện tại](../V2.2.md#deployment-and-examples)
4. Dùng healthchecks và completion gates cho startup. Platform migration hoàn tất trước bootstrap/API/workers. Identity migration và provision hoàn tất trước Identity API. Execution kiểm tra namespace sẵn sàng và Control full stack kiểm tra OIDC discovery/backchannel đã cấu hình. Giữ kiểm tra dependency có timeout và hoạt động được cả khi plane chạy với infra đã khởi động riêng lẫn khi root đưa tất cả service lên cùng lúc. Build target của từng plane restore/publish các project cần cho plane đó; root solution vẫn là build chung. [Compose startup order](https://docs.docker.com/compose/how-tos/startup-order/)

Các lệnh đích dưới đây sẽ được ghi trong README khi Compose mới được triển khai.

```bash
# Chạy toàn bộ hệ thống từ root
docker compose up -d --build --wait

# Chạy Control Plane riêng từ root
docker compose -p wion-control-dev -f compose.infrastructure.yaml up -d --build database-migrations
docker compose -p wion-control-dev -f compose.infrastructure.yaml wait database-migrations
docker compose -p wion-control-dev -f src/ControlPlane/compose.control.plane.yaml up -d --build --wait

# Runner của từng suite tự áp dụng cùng quy trình lên stack test riêng
bash src/IdentityPlane/tests/run.sh
bash src/ControlPlane/tests/run.sh
bash src/ExecutionPlane/tests/run.sh
bash tests/run-e2e.sh
```

### Quyền sở hữu test

| Vị trí đích | Test hiện có cần phân loại | Điều kiện pass |
| --- | --- | --- |
| `src/IdentityPlane/tests/` | Phần Identity-only của `test_openiddict.py`, API và console Identity. | DB mới apply Identity migrations, provision thành công, discovery/PKCE/token flows chạy, revoke làm token mất hiệu lực. Cả Control và Execution tắt. |
| `src/ControlPlane/tests/` | `AuthoringApiTests`, draft/CAS, project membership, task registry và phần API-only của governance. Console tests qua entry point của plane. | Scope/RBAC, exact version pins, audit và CAS đúng. Admission/cancel/approval hợp lệ ghi durable outbox; replay command không tạo dòng mới. Temporal và Execution tắt. |
| `src/ExecutionPlane/tests/` | Runtime unit, `AuthorityAndReceiptTests`, `TaskWorkerTests`, `WorkerRecoveryTests`, các test Temporal notification và connector khi fixture tự seed. Chuyển `TaskRuntimeTests` và pure evaluator tests về cùng runtime. | Consume fixture outbox, bind đúng queue/fence, replay không gửi lại, revoke chặn release, accounting và reconciliation đúng. Cả Control và Identity tắt trong suite mock mặc định. |
| `src/Workflow/tests/`, `src/Persistence/tests/` | Compiler/YAML/plan unit tests; `PlatformMigrationTests` và `ScopedPersistenceTests` của thư viện dùng chung. | Workflow suite chạy không cần hạ tầng. Persistence suite chỉ cần PostgreSQL mới và test roles. |
| `tests/` ở root | Luồng HTTP + worker thật của `ControlPlaneRunTests`, phần xuyên plane của governance, protected ERP MCP smoke và bài E2E OIDC mới. | Test chạy trên cả ba plane; lấy token thật, validate/publish/admit qua API, thấy outbox được ACK, Temporal chạy đúng execution rồi GET kết quả bền vững. |

Phân loại theo từng test case và dependency thực tế. Tách class vừa test authoring vừa test execution thay vì dời nguyên class. Tiếp tục chạy đủ test cũ trong lúc chuyển vị trí. Suite plane dùng migration history riêng, test IDs và quyền test scoped. Suite root dùng HTTP/OIDC cho hành động nghiệp vụ, có thể đọc trạng thái outbox/Temporal bằng test probe riêng để xác minh các mốc bền vững. [Danh mục test hiện tại](../../tests/README.md)

### Trách nhiệm theo process

| Process | Sở hữu | Queue gốc hoặc đầu vào | Credential pool |
| --- | --- | --- | --- |
| `Execution.Workflow.Worker` | Chạy workflow đã đăng ký và control activities. Đọc pinned plan, điều phối graph, chờ approval, xác minh kết quả khi join/finalize. | `wionagent.workflow.v4` | `task` |
| `DurableDispatch.Worker` | Claim, gửi và ACK/retry các command start/approval/cancel. Theo dõi trạng thái terminal để cập nhật projection. | PostgreSQL outbox và Temporal client | `dispatch` |
| `Execution.Task.Worker` | Chạy task activity và resolve executor theo `TaskKind`, gồm pure, custom và governed tools. | `wionagent.task.v1` | `task` |
| `Execution.Agent.Worker` | Chạy agent activity, metered inference và function read-only đã pin. | `wionagent.agent.v3` | `agent` |

`Execution.Workflow.Worker` là composition root mỏng cho `Runtime.Temporal` và control activities. Host này đăng ký `DynamicWorkflow` cùng các activity load plan, graph, approval và finalize. Task host chỉ đăng ký task queue và task adapters. Hai process Workflow/Task dùng chung pool `task` theo contract dùng chung, với queue, activity binding và slots riêng. `DurableDispatch.Worker` dùng `dispatch` credential và gọi Temporal qua `IWorkflowEngine`. [Đăng ký Workflow Worker](../../src/ExecutionPlane/Workers/Execution.Workflow.Worker/Program.cs) · [Đăng ký Task Worker](../../src/ExecutionPlane/Workers/Execution.Task.Worker/Program.cs) · [Queue và pool binding](../../src/ExecutionPlane/Runtime.Abstractions/Workflows/DynamicExecution.cs#L32) · [Dispatcher entry point](../../src/ExecutionPlane/Workers/DurableDispatch.Worker/Program.cs)

### Đóng gói deployment ban đầu

| Deployment | Process |
| --- | --- |
| Agent | `Execution.Agent.Worker` |
| Task | `Execution.Task.Worker` |
| Workflow Control | `Execution.Workflow.Worker` và `DurableDispatch.Worker` chạy trong hai container cùng Pod. |

Deployment chỉ quyết định các process chạy ở đâu và scale cùng nhau hay riêng. Mỗi process có entry point, credential, scope, readiness và giới hạn concurrency riêng. Giai đoạn đầu, scale hoặc rollout Workflow Control tác động cả hai container. Khi tuổi command pending hoặc thời gian commit đến delivery ACK tăng trong khi workflow queue vẫn ổn, chuyển nguyên container Durable Dispatch sang deployment riêng. Tách sớm hơn nếu cần rollout hoặc failure domain riêng. Cùng outbox leases, stable command/workflow IDs và routing áp dụng cho cả hai cách đóng gói. [Dispatcher delivery loop](../../src/ExecutionPlane/Workers/DurableDispatch.Worker/DurableDispatchService.cs#L47) · [Outbox lease store](../../src/ExecutionPlane/Runtime.Infrastructure/Outbox/PostgresOutbox.cs)

## Các phase triển khai

Phase 0–5 tạo baseline, tách hạ tầng/plane và khép kín full-stack E2E trên baseline trước Phase 9. Các phase 2–4 có thể triển khai riêng sau Phase 1. Phase 6–11 tiếp tục refactor runtime trên các suite đã tách. Mỗi phase hoặc PR con có lệnh chạy và kết quả nghiệm thu riêng.

| Phase | Phạm vi | Điều kiện hoàn tất |
| --- | --- | --- |
| **0 — Baseline** | Chốt workload, inventory Compose/test và lưu replay fixtures. | Locked build, test baseline và danh sách test có owner mới. |
| **1 — Hạ tầng dùng chung** | Tách infrastructure Compose, migrations, build targets và test isolation. | Fresh infra lên đúng thứ tự, hai stack test chạy song song với database, namespace và port riêng. |
| **2 — Identity độc lập** | Compose riêng, tách migration/provision, chuyển suite Identity. | Identity API/console và suite chạy khi hai plane còn lại tắt. |
| **3 — Control độc lập** | Compose riêng, bootstrap và chuyển test authoring/governance/API. | Publish và admission ghi durable DB state/outbox khi Temporal và Execution tắt. |
| **4 — Execution độc lập** | Compose riêng, tách Workflow Worker, fixture seed contract và chuyển runtime integration tests. | Outbox → Temporal → worker chạy với Control và Identity tắt. |
| **5 — Full stack và root E2E** | Root Compose include ba plane, cấu hình OIDC thật và hoàn tất di chuyển test. | Một lệnh lên cả hệ thống. E2E đi từ Identity tới accepted output qua API → outbox → Temporal. |
| **6 — Planning** | Đổi tên project và gom validation dùng chung. | Exact plan bytes, digest, version IDs và replay khớp baseline. |
| **7 — Task prepare** | Truyền task pin và input từ prepare đến executor. | Pure/custom đọc input một lần trước evaluate và giảm SQL trên cùng workload. |
| **8 — Tool gateway** | Gom contract `IToolInvoker` và tách HTTP/MCP adapters. | Hai caller dùng cùng cổng; HTTP giảm lượt đọc trùng và giữ durable claim/receipt. |
| **9 — Temporal fan-out/fan-in** | Version mới cho structured parallel. | Graph thí điểm giảm một fork activity, các nhánh và join vẫn bị ràng buộc bởi durable state. |
| **10 — PostgreSQL hot path** | Commit pure output cùng journal, batch immutable/live reads theo boundary. | Có so sánh trước/sau theo từng loại activity và kiểm chứng revoke/fence. |
| **11 — Scale và rollout** | Kiểm thử capacity, recovery và cutover. | Agent, Task và Workflow Control scale độc lập, có bằng chứng khi nào cần tách riêng dispatcher. |

### Phase 0 — Tạo baseline đo được

1. Dùng workload cố định gồm một pure task, HTTP read-only, registered MCP, agent mock, fan-out/join và approval dẫn đến mutation thử nghiệm. Đo warm/cold cache và tách fresh execution, receipt replay, retry. Ghi nhận replay history từ dữ liệu synthetic của các flow bị tác động.
2. Đếm activity schedule, SQL commands, scoped connection checkouts và `set_config` theo từng activity. Đo cùng concurrency và cấu hình, ghi p50/p95 activity duration, `schedule-to-start`, thời gian giữ/đợi lock và pool wait. Đo riêng tuổi command pending lâu nhất và thời gian commit tới delivery ACK. Tách SQL command count khỏi wire round-trips nếu driver gộp lệnh. Chỉ dùng tập nhãn cố định như pool, loại activity, phase và outcome.
3. Lưu exact canonical bytes/digest/IDs của một representative plan và task từ DSL hiện tại. Chạy baseline bằng các regression sẵn có rồi dùng cùng workload để so sánh. Số SQL từ đọc mã chỉ dùng để chọn điểm đo. Baseline thực đo sẽ xác định mức giảm cần giữ qua các phase.
4. Lập bảng service/build target/port/job từ các Compose hiện có và gán owner cho từng nhóm test. Ghi trạng thái locked build, unit, test local auth và OIDC/ERP smoke hiện hành để đối chiếu lúc chuyển.

### Phase 1 — Tách hạ tầng dùng chung

1. Gom PostgreSQL/roles, Temporal DB/schema, service, namespace và `Database.Migrations` vào `compose.infrastructure.yaml`. Giữ idempotent provisioning, thứ tự migrator trước bootstrap và tách role/schema history của Identity khỏi platform. Tách Docker build target theo host để mỗi plane publish đúng các project cần chạy.
2. Tạo runner hạ tầng cho test với tên Compose project và endpoints riêng từng lần chạy. Runner hỗ trợ PostgreSQL-only cho Identity/Control và PostgreSQL + Temporal cho Execution/full stack. Rà build contexts và bind mount paths khi Compose được gọi trực tiếp hoặc qua root `include`.
3. **Gate test.** `docker compose config --quiet` hợp lệ cho các config mới. PostgreSQL, migration jobs và Temporal namespace lên từ volume rỗng. Khởi động lại giữ dữ liệu và migration history. Chạy hai stack cạnh nhau để kiểm tra volume, DNS, namespace và port isolation. Chuyển `PlatformMigrationTests`/`ScopedPersistenceTests` theo owner và giữ các ca legacy 001–008 đã có.

#### Nhật ký Phase 1 · 2026-12-21

- [`compose.infrastructure.yaml`](../../compose.infrastructure.yaml) sở hữu PostgreSQL, platform roles, `Database.Migrations`, Temporal DB/schema/server và namespace. Root và Compose test dùng chung định nghĩa qua `include`. Root dùng tên project `wionagent-execution-v18` để gắn đúng volume đã có. Identity overlay provision `wion_identity` với role và EF history riêng. [Compose test](../../compose.test.yaml) · [Hướng dẫn triển khai](../../deploy/postgres/README.md#fresh-local-installation)
- [`Dockerfile`](../../Dockerfile) chuyển từ một locked restore toàn solution và publish bảy host chung sang locked restore/publish theo từng target. Build target migrator chỉ restore ba project trong dependency graph của nó. Root solution tiếp tục là entry point cho locked build toàn repo.
- Runner hạ tầng hỗ trợ `postgres`, `platform` và `temporal`. Mỗi lượt tạo project, database, volume và cổng loopback riêng. Chế độ `temporal` cấp thêm namespace riêng. Runner E2E của phase này dùng job migrate của deployment rồi để fixture kiểm tra managed history. Suite Persistence chạy hai class migration/RLS chỉ với PostgreSQL, giữ các ca adoption 001–008. [Runner hạ tầng](../../tests/with-infrastructure.sh) · [Runner hồi quy](../../tests/run-cross-plane-regressions.sh) · [Suite Persistence](../../src/Persistence/tests/run.sh) · [Lệnh chạy và biến môi trường](../../tests/README.md)

| Nghiệm thu | Kết quả |
| --- | --- |
| Compose và build | `config --quiet` pass cho root, infra trực tiếp, test, Identity standalone, Execution overlay, Console, ERP và ERP + refund overlay trên Compose 5.8.1. Build context và bind mount resolve đúng khi gọi từ `/tmp`. Locked restore, Release build và formatter pass. |
| Fresh startup và restart | PostgreSQL 17.4 và Temporal 1.32.0 lên từ volume rỗng. Sau `stop`/`up`, project mẫu, migration ID `20261221081947_InitialPlatformBaseline` và namespace ID giữ nguyên. Temporal history schema vẫn `1.19` với 21 bản ghi migration, visibility schema vẫn `1.14` với 16 bản ghi. |
| Hai stack song song | Kiểm tra port PostgreSQL/Temporal, database, PostgreSQL cluster ID, volume và mạng Compose riêng. DNS nội bộ resolve `postgres` và `temporal`. Mỗi server từ chối namespace của stack kia. Runner dọn cả hai stack và giữ đúng exit code khi command thất bại. |
| Suites | Workflow Unit 85/85, Runtime Unit 27/27, Persistence 3/3 và Execution E2E 97/97 trong 5 phút 6 giây. E2E kiểm chứng version pin, tenant isolation, stale attempt fence, artifact đã xác minh và không gửi lại khi worker chết sau claim. Runner hoàn tất cleanup. |
| Identity overlay độc lập | Chỉ PostgreSQL và Identity API chạy. Discovery pass sau khi API sẵn sàng. Identity ghi một EF migration vào `wion_identity`, database platform chưa có migration history. |
| Smoke qua Compose root | Sáu nhánh refund pass. OpenIddict discovery, PKCE, refresh và auth Control API pass. ERP/MCP ghi một downstream lookup qua duplicate admission và chặn admission mới sau khi revoke grant. |

Kết quả dùng PostgreSQL và Temporal thật, model mock và connector synthetic. Số đo workload và replay fixtures của Phase 0 vẫn cần thực hiện trước khi dùng chúng làm mốc so sánh cho refactor runtime.

**Bàn giao Phase 2.** Dùng chế độ `postgres` của runner cho Identity và gọi đúng project/network từ Compose của plane. Tách `--migrate`, `--provision` và Identity API từ overlay hiện tại. Gate readiness bằng discovery sau khi Identity API nghe cổng. Chuyển các ca OpenIddict chỉ cần Identity sang suite riêng, giữ các ca gọi Control API trong smoke xuyên plane. Dừng service của plane trước khi runner hạ tầng dọn network.

### Phase 2 — Chạy và test Identity Plane riêng

1. Tạo `compose.identity.plane.yaml` cùng `README.md`, `architecture.md`, `AGENTS.md` và `tests/run.sh`. Tách job `--migrate`, `--provision` và Identity API runtime. Identity Console lấy cấu hình issuer theo profile của plane. Di chuyển các ca OpenIddict chỉ cần Identity vào suite của plane.
2. **Gate test.** Sau khi chỉ PostgreSQL sẵn sàng, một lệnh plane Compose chạy migration/provision rồi Identity API/console. Xác nhận discovery, PKCE login/token, refresh, revoke/session và role quản trị. Test restart với key/data volumes test. Các ca dùng Identity token gọi Control API chuyển vào root E2E.

#### Nhật ký Phase 2 · 2026-12-21

- Identity Plane có Compose, hướng dẫn chạy riêng, tài liệu kiến trúc và runner dùng chế độ `postgres` của hạ tầng test. Overlay tại root dùng lại định nghĩa Identity cho ERP và Control Console. Console overlay truyền cùng issuer và callback cho job provision lẫn API. [Compose Identity](../../src/IdentityPlane/compose.identity.plane.yaml) · [README](../../src/IdentityPlane/README.md) · [Kiến trúc](../../src/IdentityPlane/architecture.md) · [Runner](../../src/IdentityPlane/tests/run.sh)
- Startup theo thứ tự tạo DB/roles → `--migrate` → cấp quyền ứng dụng → `--provision` → API healthy qua OIDC discovery. Migration dùng role owner. Provision và API dùng `wion_identity_runtime`; quyền lên EF history thuộc owner. Hai jobs dùng image build backend; image phục vụ có thêm bản build Angular. [Role provisioning](../../deploy/postgres/provisioning/local-identity-database.sql) · [Runtime grants](../../deploy/postgres/provisioning/local-identity-runtime-grants.sql) · [Dockerfile](../../Dockerfile)
- Khóa ký/mã hóa OIDC và key ring Data Protection đi vào volume `identity-keys`. Lần kiểm tra đầu tiên sau khi tái tạo API giữ được token nhưng mất phiên cookie. Cấu hình key ring rõ ràng trên volume đã sửa ca hồi quy này. [Cấu hình deployment](../../src/IdentityPlane/compose.identity.plane.yaml) · [Ca restart](../../src/IdentityPlane/tests/test_identity.py)

| Nghiệm thu | Kết quả |
| --- | --- |
| Compose, build và format | Compose config hợp lệ cho Identity riêng, overlay cũ, ERP và Control Console. Locked restore, Release build và formatter pass. Workflow Unit 85/85, Runtime Unit 27/27. |
| Identity độc lập | 12 kiểm tra pass trên PostgreSQL 17.4 mới với hai service đang chạy là `postgres` và `identity-api`. Suite kiểm tra discovery, S256 PKCE, code một lần, refresh cạnh tranh, quản trị user và client, đổi secret, revoke session và logout CSRF. Console tải entry point, bundle và đăng nhập qua public client riêng. |
| Restart và quyền DB | Restart PostgreSQL, tái tạo API, chạy lại jobs trên cùng volume và giữ nguyên migration history. JWKS, token cấp trước restart, refresh token và cookie đăng nhập tiếp tục hoạt động. Runtime role dùng quyền DML và bị từ chối quyền tạo object hoặc truy cập history. EF history chỉ xuất hiện trong `wion_identity` khi chạy riêng Identity. |
| Lỗi provisioning và phục hồi | Seed password không hợp lệ chặn Identity API. EF history đã commit vẫn còn và database chưa có user hay OAuth client. Chạy lại với seed hợp lệ trên cùng volume tạo đúng một administrator và console client, sau đó discovery sẵn sàng. |
| Smoke xuyên plane | OpenIddict → Control API pass trên cả ERP và Console overlays. Proxy phục vụ hai console và callback đã provision. Luồng ERP/MCP qua Temporal ghi đúng một lookup khi admission lặp lại và chặn admission mới sau revoke. [Smoke OpenIddict/Control](../../tests/smoke/test_openiddict.py) · [Smoke ERP/MCP](../../tests/smoke/test_erp_mcp.py) |

**Bàn giao Phase 3.** Dùng chế độ `platform` của runner để chạy PostgreSQL và migration platform. Tách Compose cho Control API, Control Console và bootstrap theo owner. Dùng auth `local` cho suite Control độc lập và giữ smoke OIDC xuyên plane làm kiểm tra tương thích.

### Phase 3 — Chạy và test Control Plane riêng

1. Tạo `compose.control.plane.yaml` và bộ docs/runner của plane. Đưa Control API, Control Console và bootstrap job cần thiết về cùng owner. Dùng auth `local` trong profile độc lập. OIDC thật được bật bằng cấu hình full stack. Dời các test authoring, RBAC, policy, registry, API và UI có thể chạy với platform DB.
2. **Gate test.** Với Identity, Execution và Temporal tắt, Control vẫn validate/publish workflow, kiểm tra version pin, idempotency/CAS, role và tenant scope. Admission hợp lệ trả `202` và commit đúng một run/input/start outbox. Retry request giống nhau dùng cùng admission. Test cancel hoặc approval theo trạng thái fixture đã provision, rồi kiểm tra command outbox trong DB. Test read projections qua API. Worker start xảy ra ở suite Execution hoặc root E2E.

#### Nhật ký Phase 3 · 2026-12-21

- Compose Control sở hữu bootstrap, API và Console, dùng lại PostgreSQL, roles và migration của hạ tầng chung. Bootstrap hoàn tất trước API. `/readyz` kiểm tra managed schema với cả hai connection scoped trước khi Console sẵn sàng. Root Compose dùng lại bootstrap và API từ Control. Overlay Console cấu hình OIDC cùng issuer và callback với Identity. [Compose Control](../../src/ControlPlane/compose.control.plane.yaml) · [README](../../src/ControlPlane/README.md) · [Kiến trúc](../../src/ControlPlane/architecture.md)
- Console độc lập kiểm tra token cục bộ qua `/v1/access`, giữ token trong bộ nhớ và dùng quyền hiện hành của API khi đọc hoặc ghi theo project. Suite browser dùng chung kịch bản authoring, dừng ở run `accepted` khi chạy riêng và đọc receipts, ledger và accepted output khi chạy cùng workers. [Browser smoke](../../src/ControlPlane/ControlPlane.Web/tests/control-smoke.mjs) · [Nhật ký Console](../../src/ControlPlane/ControlPlane.Web/IMPLEMENTATION-LOG.md)
- Chuyển 18 ca chỉ cần API/DB về suite Control, gồm authoring/drafts, scope và RBAC, service account, provider policy/credential, model entitlement và task registry. Giữ ca dispatch, worker, receipt và terminal outcome ở root. Thêm ca `RunOutboxTests` kiểm tra commit admission/cancel qua HTTP và đọc đối chiếu dữ liệu bền vững. [Runner](../../src/ControlPlane/tests/run.sh) · [Ca outbox](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/RunOutboxTests.cs)

| Nghiệm thu | Kết quả |
| --- | --- |
| Compose và build | Compose config hợp lệ cho Control riêng, root, Execution overlay, ERP và Console OIDC. Kiểm tra build context và bind mount khi gọi từ `/tmp`. Locked restore, Release build và formatter pass. `npm ci` và Angular production build pass. |
| Control độc lập | 19/19 integration test và Chromium smoke pass. Stack có ba service đang chạy là PostgreSQL, Control API và Console. Verify/publish dùng cùng workflow version, draft CAS và các ca policy/registry pass. |
| Admission và cancel | Gửi lại cùng admission nhận `202` với cùng run/deployment. PostgreSQL có một run, một input artifact khớp reference và một `start` pending. Gửi lại cùng cancel nhận `204`, cancel ID khác bị `409`, DB giữ đúng một `cancel` pending và API trả `cancel_requested`. |
| Cross-plane Console | Smoke OpenIddict → Control API pass. Chromium qua root stack xác nhận đăng nhập OIDC, live scope và revocation, exact publication, admission recovery, receipts, accepted output và ledger với model mock. |
| Demo root | Cả sáu nhánh refund chạy qua Compose root, gồm task-only với receipt HTTP và luồng eligible review dùng một lượt gọi model mock. |
| Regression .NET | Workflow Unit 85/85, Runtime Unit 27/27 và Execution E2E 79/79 trong 4 phút 48 giây. 18 ca chuyển sang suite Control và ca outbox mới đều chạy trong lượt Control độc lập. |

**Bàn giao Phase 4.** Tách composition root Workflow Worker từ Task Worker theo queue và credential pool của baseline. Dùng runner `temporal` cho suite Execution độc lập. Seed deployment, grants và admission bằng publisher/store từ fixture ngoài host, rồi kiểm tra dispatcher và workers khi Control và Identity tắt.

### Phase 4 — Chạy và test Execution Plane riêng

1. **PR 4a — Host ownership.** Tạo `Execution.Workflow.Worker` từ phần đăng ký queue control hiện có. Đăng ký một queue family cho mỗi host Workflow/Task, dùng lại shared hosting và policy binding. `WION_TASK_QUEUES=control` của Task image hiện tại có thể dùng làm bước chuyển tiếp. Kiểm chứng cùng workflow type, queue, activity IDs và credential pools của baseline trước cutover.
2. **PR 4b — Plane stack và fixture.** Tạo `compose.execution.plane.yaml` và bộ docs/runner của plane. Compose chạy Workflow, Task, Agent và dispatcher. Cập nhật worker fixture theo bốn composition roots, dùng lại publisher/admission store để provision phiên bản và outbox trong test. Dời runtime unit, receipt/fence, connector, worker recovery và replay tests theo boundary đã nêu.
3. **Gate test.** Với Identity và Control tắt, test từ committed outbox tới dispatcher ACK, một Temporal execution, task/agent activity và durable terminal projection. Chạy pure, HTTP/MCP synthetic, mock agent, parallel và approval đã seed qua contract. Assert wrong queue/superseded attempt bị từ chối, crash sau claim không resend, settle/ledger và `needs_reconciliation` còn đúng. Chạy workflow-only capacity dưới tải task và replay history cũ với host mới.

#### Nhật ký Phase 4 · 2026-12-21

- Workflow Worker nhận phần workflow/control từ Task Worker. Mỗi host đăng ký một queue family và có slots riêng trong cùng pool `task`. Workflow type, activity names/IDs, các queue và contract của baseline tiếp tục dùng cho cả history cũ lẫn run mới. Root Compose gọi cùng định nghĩa worker để giữ demo hiện hành. [Workflow Worker](../../src/ExecutionPlane/Workers/Execution.Workflow.Worker/Program.cs) · [Task Worker](../../src/ExecutionPlane/Workers/Execution.Task.Worker/Program.cs) · [Compose Execution](../../src/ExecutionPlane/compose.execution.plane.yaml)
- Suite độc lập chạy bốn host và connector synthetic với PostgreSQL và Temporal mới. Fixture dùng publisher và admission store để provision pins, grants và outbox. Runtime unit, worker recovery, receipt, fence, connector và replay chuyển về Execution Plane. Các ca đi qua Control API và worker giữ ở suite root. [Runner](../../src/ExecutionPlane/tests/run.sh) · [Hướng dẫn](../../src/ExecutionPlane/README.md)

| Nghiệm thu | Kết quả |
| --- | --- |
| Compose độc lập | Build image với locked restore. PostgreSQL, Temporal và bốn worker healthy trong cùng stack. Identity và Control tắt. |
| Outbox và authorization | Một lệnh `start` từ `pending` sang `sent`; xác minh engine run ID, workflow type, đúng queue và activity ID, và accepted artifact. Sai queue bị từ chối trước khi có lease; attempt cũ bị fence. |
| Retry, accounting và capacity | Pure task, synthetic HTTP/MCP, mock model, parallel và approval pass. Khi cả hai slot task đang bận, Workflow Worker vẫn resolve approval. Kill sau committed claim giữ receipt mơ hồ, ledger/hold và `needs_reconciliation`; connector ghi đúng một effect cho mỗi claim. |
| Replay | Bản Task Worker trước khi tách tạo history đang chờ approval ở profile `control`. Workflow Worker mới tiếp tục cùng execution. Signal, Update, replay SDK và kết quả bền vững đều pass. |
| Regression | Locked restore, Release build và formatter pass. Workflow Unit 74/74, Runtime Unit 42/42, Execution Integration 58/58 và root E2E 18/18. Demo refund sáu nhánh và smoke OpenIddict/MCP bảo vệ qua Compose root pass với model mock và connector synthetic. |

**Bàn giao Phase 5.** Root hiện dùng lại định nghĩa các worker từ Execution Compose. Ghép ba plane và hạ tầng thành full-stack mặc định, rồi đưa root runner qua hành trình OIDC và Control API của stack đó.

### Phase 5 — Root Compose và E2E toàn hệ thống

1. Root `compose.yaml` tập hợp hạ tầng và ba plane từ cùng nguồn khai báo. Cấu hình OIDC, issuer/backchannel, console routes và demo mock end-to-end. Chuyển các overlay ví dụ về đúng owner, giữ compatibility entry points cần thiết đến khi smoke và docs chuyển xong. Root runner dùng cùng root Compose với project/credentials test riêng. Root `tests/` chỉ giữ suite vượt qua boundary nhiều plane.
2. **Gate test bắt buộc.** Từ volume rỗng, chạy root `docker compose up -d --build --wait`. Qua Identity thật lấy token human, dùng token gọi Control API tạo/validate/publish workflow, admit run và đọc kết quả. Test probe quan sát `start` outbox được ACK, stable Workflow ID được bind, Temporal history schedule task và agent activity, và accepted artifact xuất hiện trong run result. Root E2E lấy token và tạo run qua HTTP. Seed ban đầu thiết lập cấu hình demo, định danh và grants.
3. **Gate recovery.** Dừng dispatcher trước admission, assert `202` + outbox pending và Temporal chưa có execution; bật dispatcher rồi xác nhận run đi tới terminal và chỉ có một execution. Chạy approval/cancel qua Control API tới đúng execution và kiểm chứng durable outcome. Giữ protected ERP MCP/OIDC regression hiện hành ở suite xuyên plane phù hợp. Chạy root E2E trên full stack, sau đó chạy ba plane runners riêng để xác nhận dependency sau khi chuyển suite.

#### Nhật ký Phase 5

- Root Compose include hạ tầng và định nghĩa service của cả ba plane. Các file chạy riêng dùng lại cùng định nghĩa. Root dùng Console trên cổng 8094 làm issuer công khai cho OpenIddict, callback và logout. Control kiểm tra discovery và signing keys qua backchannel nội bộ trước khi sẵn sàng. Hai console dùng chung origin. [Root Compose](../../compose.yaml) · [Hướng dẫn chạy](../../README.md)
- Runner mặc định tạo project, database, namespace và credentials riêng rồi chạy cùng root Compose. Test đăng nhập OpenIddict, gọi Control API để tạo project, validate, publish và admit, sau đó dùng probe chỉ đọc để đối chiếu PostgreSQL với Temporal. Chuyển compiler/YAML tests về `src/Workflow/tests`. Giữ 18 ca HTTP–worker cần fixture riêng ở runner hồi quy. [Runner root](../../tests/run-e2e.sh) · [Hướng dẫn test](../../tests/README.md)

| Nghiệm thu | Kết quả |
| --- | --- |
| Khởi động từ volume mới | Hai console, hai API và bốn worker sẵn sàng trên PostgreSQL và Temporal mới. Identity giữ database và EF history riêng. |
| E2E với dispatcher tắt | Identity cấp access token cho user thật. Control trả `202` cho hai lần gửi cùng admission. PostgreSQL có một input artifact và một lệnh `start` pending, Temporal chưa có execution. Bật dispatcher, lệnh chuyển sang `sent`, đúng một execution có task và agent activity, API trả accepted output. |
| Approval và cancel | Decision và cancel gửi lại qua HTTP giữ đúng một outbox command cho mỗi thao tác. Temporal Update và cancel được ghi vào history của run tương ứng. Control trả kết quả approved hoặc trạng thái canceled bền vững. |
| Plane độc lập | Identity protocol và Identity Console pass. Control 19/19 và Chromium độc lập pass. Execution chạy đủ bốn worker khi Identity và Control tắt. Runtime Unit 42/42, Execution Integration 58/58. |
| Hồi quy | Locked restore, Release build, formatter, Workflow Unit 74/74 và 18/18 ca cross-plane pass. Chromium qua root kiểm tra OIDC, live scope, draft, receipt và ledger. Demo refund sáu nhánh pass với model mock và connector synthetic. ERP MCP qua OpenIddict xác nhận đúng một tác vụ downstream sau admission trùng và chặn admission mới khi revoke. |

**Bàn giao Phase 6.** Dùng ba plane runners và root E2E để kiểm chứng việc chuyển compiler/validator sang Workflow.Planning. So sánh plan bytes và pins trên cùng các definition của baseline.

### Phase 6 — Đổi tên thư viện và làm rõ boundary dùng chung

1. Đổi folder, project, assembly và namespace sang `Workflow.Planning`. Cập nhật solution, references trực tiếp của caller, test imports và project entries trong lockfiles. Tách đổi tên cơ học thành PR riêng nếu diff lớn.
2. Chuyển `TaskCompiler.Normalize` về `TaskDefinitionCompiler` và canonical kind/spec validation về `TaskCapabilityValidator`. Chuyển pure plan validation khỏi `PublishedCatalog` sang `WorkflowPlanValidator`. Catalog giữ việc tra scoped rows, đọc immutable dependencies và kiểm tra digest/pins từ DB. Control Plane giữ publish authorization trong feature slice. Trên đường HTTP publish, tái sử dụng plan từ authoring preparation nếu publisher nhận được cùng tập pins đã resolve trong cùng transaction; các entry point như bootstrap vẫn compile từ definitions của mình.
3. Giữ canonical encoding, format của baseline, activity/queue IDs và serialized values hiện hành trong phase này. Dọn tài liệu đang liệt kê `tool`/`activity` là node types. Rà reference của `NodeKind`/`WorkflowTemplate` cũ trước khi lên PR dọn riêng. [Graph compiler hiện tại](../../src/Workflow/Workflow.Planning/Workflows/WorkflowPlanCompiler.cs) · [Capability reader](../../src/ExecutionPlane/Runtime.Infrastructure/Publication/Definitions/CapabilityReader.cs)

#### Nhật ký Phase 6

- Đổi project, assembly và namespace sang `WionAgent.Workflow.Planning`. Thư viện chỉ tham chiếu `Workflow.Definitions`. Compiler và validator dùng chung quy tắc cho phiên bản plan, task spec và capability pin. SQL, đọc các version bất biến và kiểm tra quyền hiện hành vẫn thuộc Control và Execution. [Workflow.Planning](../../src/Workflow/Workflow.Planning/README.md)
- HTTP publish và draft publish dùng trực tiếp kết quả compile từ tập capability đã resolve trong cùng transaction. Publisher đối chiếu version ID của plan và cả ID lẫn digest của từng pin trước khi ghi. Fixture và các entry point truyền definition vẫn có đường compile bình thường. [Authoring preparation](../../src/ControlPlane/ControlPlane.Api/Features/Authoring/AuthoringCompiler.cs) · [Publisher](../../src/ExecutionPlane/Runtime.Infrastructure/Publication/Definitions/DefinitionPublisher.cs)
- `NodeKind` và `WorkflowTemplate` chỉ được tham chiếu trong các record và interface cũ thuộc Runtime.Abstractions. Giữ các kiểu public này để xem xét trong đợt dọn compatibility riêng.

| Nghiệm thu | Kết quả |
| --- | --- |
| Canonical content | 12 plan từ workflow YAML và hai capability HTTP/rule của demo khớp từng byte trước và sau refactor. Workflow version ID và digest của plan/capability khớp baseline. Thêm ca kiểm chứng plan có sai task/function pin bị từ chối dù version ID khớp nội dung. |
| Build và Workflow | Locked restore, Release build và formatter pass. Workflow Unit 87/87. |
| Control và Identity | Control 19/19, Chromium standalone và Identity protocol/console pass. |
| Execution và replay | Runtime Unit 42/42 và Execution Integration 58/58 trên PostgreSQL và Temporal mới. Binary Workflow Worker trước Phase 6 tạo history đang chờ approval. Worker mới tiếp tục cùng execution và replay thành công với Signal lẫn Update. |
| Root Compose | E2E OIDC xác nhận publish và admit qua API, ACK outbox, đúng một execution và accepted output. Protected ERP MCP giữ receipt, chặn admission mới sau revoke và ghi đúng một tác vụ downstream sau admission trùng. Demo refund sáu nhánh pass với task HTTP/rule và model mock. |
| Hồi quy xuyên plane | 18/18 trên stack mới. Lượt chạy đồng thời ban đầu qua 18 assertions nhưng timeout khi PostgreSQL dọn database connector. Lượt chạy lại hoàn tất cả test và cleanup. |

**Bàn giao Phase 7.** Dùng `TaskCapabilityValidator` trong đường prepare có lease và chuyển exact task pin cùng artifact đã xác minh qua các lời gọi nội bộ của task activity.

### Phase 7 — Prepare một lần trong task activity

1. Tận dụng `DynamicStepPreparation` để dựng `PreparedTask` sau khi bind exact lease, xác minh node đang được phép chạy và validate artifact. `TaskActivities` truyền dữ liệu này vào `TaskRuntime`; registry chọn executor theo `TaskKind` đã pin.
2. Bỏ lượt resolve pin và tải lại input cho pure/custom. Đưa các kiểm tra cần trước evaluate vào đường prepare với thứ tự project-policy lock rồi run lock ở nơi cần lock cả hai. Giữ kiểm tra live độc lập ở journal trước release. Tách lượt đọc mutable state ra khỏi việc tái sử dụng pin/input bất biến trong cùng attempt.
3. Thử trên pure/custom trước. Bật theo cùng đường activity chuẩn cho HTTP/MCP trong Phase 8 khi gateway nhận được prepared data. Chứng minh prepared attempt cũ, input khác và project khác đều bị từ chối ở durable boundary. [Preparation hiện tại](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepPreparation.cs) · [Authority and receipt tests](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/AuthorityAndReceiptTests.cs)

#### Nhật ký Phase 7

- `DynamicStepPreparation` dựng `PreparedTask` từ pin đã qua `TaskCapabilityValidator` và JSON đã xác minh trong attempt có lease. `TaskRuntime` đối chiếu request với dữ liệu đã prepare rồi chọn executor theo `TaskKind`. JSON chỉ đi qua các lời gọi nội bộ của task activity. [Đường prepare](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepPreparation.cs) · [Task runtime](../../src/ExecutionPlane/Runtime.Tasks/Execution/TaskRuntime.cs)
- Prepare kiểm tra grant của task khai báo dưới project-policy lock trước run lock. Journal kiểm tra độc lập lease, cursor, attempt, invocation, input ref, capability pin và quyền live trước khi chấp nhận output. Test xác nhận row vẫn `running` khi dùng attempt cũ, input ref sai hoặc dữ liệu prepare từ project khác. Retry sau commit trả receipt đã lưu. [Step journal](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepJournal.cs) · [Authority and receipt tests](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/AuthorityAndReceiptTests.cs)

Số lần thực thi mỗi nhóm SQL theo `pg_stat_statements` trên PostgreSQL 17.4 và Temporal mới. Giữ các worker khác cố định, đổi Task Worker từ binary của demo Phase 6 sang build Phase 7. Reset bộ đếm giữa các lượt và lọc theo role `wion_runtime` trong platform DB. Workload rule chạy ba lượt. Workload custom chạy hai nhánh `refund-dynamic` với model mock. [Pure task workload](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/DeclarativePureTaskTests.cs) · [Custom task workload](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/DynamicWorkflowTests.cs)

| Nhóm SQL | Rule Phase 6 → 7 | Custom Phase 6 → 7 |
| --- | ---: | ---: |
| Đọc capability | 18 → 9 | 30 → 26 |
| Đọc artifact | 15 → 12 | 32 → 30 |
| Đọc step row | 18 → 12 | 48 → 44 |
| Kiểm tra lease và credential | 21 → 15 | 58 → 54 |
| Kiểm tra task grant | 9 → 9 | 0 → 0 |
| Shared project-policy lock | 6 → 9 | 8 → 8 |
| **Tổng các nhóm đã đo** | **87 → 66** | **176 → 162** |

- `dotnet restore WionAgent.sln --locked-mode`, Release build và formatter cho các file C# thuộc Phase 7 đều pass. Workflow Unit 87/87.
- `CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh` pass Runtime Unit 43/43 và Execution Integration 61/61 trên PostgreSQL và Temporal mới. Các ca thu hồi grant sau admission và sau khi ghi artifact đều ghi kết quả step `failed`. Các ca retry và thay worker xác nhận số lần gửi vẫn là một sau khi claim đã commit.
- `bash tests/run-e2e.sh` pass với OIDC và model mock. Smoke xác nhận admission sống qua lúc dispatcher dừng, chỉ có một Temporal execution, output được chấp nhận, và approval/cancel đến đúng execution.

**Bàn giao Phase 8.** HTTP/MCP và registered tool tiếp tục qua đường runtime và `IToolInvoker` hiện tại. Mở rộng dữ liệu prepare cho gateway trong Phase 8 và đối chiếu input ref tại claim/confirm.

### Phase 8 — Gom cổng gọi tool và giảm lượt đọc HTTP/MCP

1. Đưa keyed handler resolution và action key derivation vào `IToolInvoker` implementation dùng chung. `ToolTaskExecutor` chuyển tiếp task đã prepare. Agent function gửi exact function pin và admitted input qua cổng riêng của agent activity, với quyền read-only và intent/receipt checks hiện hành. Giữ `TaskKind` routing ở Task Worker.
2. Tách chuẩn bị route và transport HTTP/MCP ra khỏi claim/confirm. Dùng lại prepared JSON cho HTTP; dùng operation/connection pins để dựng request một lần. Tách preflight live nhẹ khỏi tải và decode lại immutable route. Giữ check trước từng egress cần thiết, kể cả token acquisition và gửi request nếu các bước này tách nhau. Giữ fingerprint và action key tương thích để replay trỏ vào cùng receipt.
3. Commit claim trước RPC, xác nhận artifact và receipt sau RPC, rồi xác minh khi journal nhận kết quả. Một committed claim mơ hồ đi đến reconciliation. Test receipt replay, revoke giữa claim và send/release, credential rotation và worker chết sau claim/remote response. Demo refund dùng custom task `orders.lookup@1` cho lookup trên dữ liệu local. [Tool gateway](../../src/ExecutionPlane/Runtime.Tools/Gateway/ToolInvoker.cs) · [Connector tests](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/ConnectorTests.cs)

#### Nhật ký Phase 8

- Task activity truyền cùng một `PreparedTask` qua executor và gateway. MAF gọi `IToolInvoker` bằng đúng function pin và input đã admit, giữ kiểm tra intent và receipt. Gateway chọn keyed adapter và giữ nguyên action key, HTTP fingerprint và receipt format. Fixture lookup local vẫn dùng dữ liệu demo cố định. [Tool gateway](../../src/ExecutionPlane/Runtime.Tools/Gateway/ToolInvoker.cs) · [Task preparation](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepPreparation.cs)
- HTTP bind request từ input đã prepare và operation/connection pin. MCP resolve route một lần cho mỗi attempt. Trước khi lấy token hoặc thực hiện request, gateway kiểm tra lease, grant và credential revision hiện hành. MCP kiểm tra cả handshake, từng trang schema, tool call và session cleanup. Claim và confirm đối chiếu toàn bộ input ref với running step. Journal kiểm tra receipt và quyền hiện hành trước khi release. Các transaction kết thúc trước RPC. [Dispatch authority](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/ToolCallAuthority.cs) · [Receipt store](../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/ToolCallStore.cs)
- Regression dùng PostgreSQL thật và connector thử nghiệm để xác nhận rotation trong lúc lấy token chặn request, revoke sau response chặn confirm, grant đã thu hồi chặn release và retry dùng lại đúng receipt. Thay input ref bằng artifact ID khác với cùng digest bị từ chối ở cả claim và confirm. [HTTP gateway tests](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/HttpToolGatewayTests.cs)

Đếm số lần gọi SQL qua `pg_stat_statements` trên PostgreSQL 17.4, lọc role `wion_runtime` trong database thử nghiệm và reset bộ đếm giữa các lượt. Cùng một kịch bản chạy với binary Phase 7 rồi Phase 8, giữ Workflow Worker và dispatcher cố định. Workload HTTP thực hiện một GET qua task khai báo. Workload MCP đăng ký tool, chạy một lookup qua shared worker rồi kiểm tra thu hồi grant và duplicate admission. Hai lượt MCP dùng stack mới riêng. [Workload HTTP](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/HttpToolGatewayTests.cs) · [Workload MCP](../../tests/WionAgent.Execution.E2E.Tests/Scenarios/Governance/McpRegistryTests.cs)

| Nhóm truy vấn | HTTP Phase 7 → 8 | MCP Phase 7 → 8 |
| --- | ---: | ---: |
| Đọc capability | 11 → 5 | 11 → 6 |
| Đọc artifact | 7 → 4 | 5 → 3 |
| Đọc step row | 9 → 5 | 7 → 5 |
| Kiểm tra lease và credential worker | 14 → 8 | 13 → 11 |
| Đọc route đầy đủ | 3 → 1 | 4 → 1 |
| Kiểm tra grant và revision | 6 → 5 | 5 → 9 |
| Shared project-policy lock | 4 → 5 | 4 → 8 |
| **Tổng các nhóm đã đo** | **54 → 33** | **49 → 43** |

Ở workload MCP Phase 8, sáu trong chín lượt kiểm tra grant dùng truy vấn nhẹ theo ID và revision, bỏ tải và giải mã lại cấu hình route. Tổng trên là số lệnh trong các nhóm được đo trên workload thử nghiệm.

- Locked restore, Release build, formatter và Workflow Unit 87/87 đều pass. `CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh` pass Runtime Unit 49/49 và Execution Integration 67/67 trên PostgreSQL và Temporal mới.
- Root E2E với OIDC và model mock pass ở cả chế độ mặc định và `--erp`. Smoke ERP kiểm chứng OAuth client credentials, một lần gọi sau duplicate admission, credential rotation và thu hồi quyền. Ca `DeclarativeHttpTests` xác nhận chỉ một hiệu ứng được ghi khi thay Task Worker sau khi connector đã nhận yêu cầu. Các connector và business effects trong các lượt này dùng dữ liệu thử nghiệm.

### Phase 9 — Đưa fan-out/fan-in về Temporal SDK

1. Giữ graph thí điểm trong phạm vi structured `parallel → join` hiện hành. Compiler ghi thứ tự member ổn định, exact join và input lineage. Runner schedule các activity rồi dùng `Workflow.WhenAllAsync`. Join giữ all-settled semantics, xác minh branch receipts và xử lý `needs_reconciliation` trước terminal failure thông thường.
2. Gộp **kích hoạt nhóm** vào transaction đã chuyển run đến fork, hoặc admission nếu fork là entrypoint. Writer dùng scope hiện tại để ghi trạng thái run được phép. Mỗi branch vẫn prepare dưới lease riêng và đối chiếu group đã kích hoạt, exact input và pinned member. Nếu projection cần hiển thị fork, lấy từ bằng chứng kích hoạt bền vững. Receipt của một node phải đến từ writer có scope hợp lệ cho node đó. Thí điểm đạt yêu cầu khi bỏ được fork activity mà các điều kiện readiness và audit vẫn kiểm chứng được.
3. Batch đọc member receipts tại join. `map`/`join` giữ việc đọc và ghi artifact trong activity. Approval giữ `Workflow.WaitConditionAsync`, durable timer và Signal/Update cho wake-up. Operator decision, timeout arbitration và exact approved input vẫn dựa trên durable gate.
4. Vì bỏ fork activity đổi chuỗi lệnh replay, dùng plan semantics và Temporal workflow type mới cho route này. Cập nhật version binding ở publisher, catalog, admission, dispatcher và activity scope. Drain histories thuộc workflow type cũ trước cutover. Kiểm tra replay với workflow type hiện hành. Kiểm tra workflow bị ngắt lúc fan-out, sau khi một member hoàn tất và trong lúc chờ approval. [Temporal versioning](https://docs.temporal.io/develop/dotnet/workflows/versioning) · [Graph control hiện tại](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Graph/GraphControlExecutor.cs) · [Notification replay tests](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/TemporalNotificationTests.cs)

#### Nhật ký Phase 9

- Compiler và runtime dùng `dag-v5` cho cả workflow tuần tự và parallel. Worker đăng ký một lớp `DynamicWorkflow` với Temporal type `wionagent.dynamic-workflow.v4`. Các mẫu được tăng version khi định dạng plan thay đổi. [Compiler](../../src/Workflow/Workflow.Planning/Workflows/WorkflowPlanCompiler.cs) · [Temporal runner](../../src/ExecutionPlane/Runtime.Temporal/Workflows/DynamicWorkflow.cs)
- Migration thêm `execution.parallel_activations` với RLS và quyền ghi chỉ cho phép insert của runtime role. Admission hoặc bước chuyển đến fork ghi activation và cập nhật cursor cùng một transaction. Mỗi member kiểm tra artifact ref với activation dưới lease riêng. Join đọc member receipts theo batch, đối chiếu trạng thái, capability và input, rồi dùng các output refs đó khi dựng artifact của join. Endpoint steps hiển thị activation bằng attempt 0. [Activation](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Graph/ParallelActivation.cs) · [Join](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Graph/ParallelJoin.cs) · [Runbook migration](../../deploy/postgres/README.md)
- Cùng kịch bản refund parallel có approval và model mock, Temporal ghi 10 sự kiện `ActivityTaskScheduled` trong history Phase 8 và 9 trong history Phase 9. Activity giảm đi là `node:fan-out`. Join đọc các member receipts bằng một truy vấn và dùng lại output refs khi map. [Replay và đếm activity Phase 9](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/TemporalNotificationTests.cs)
- Kiểm thử Phase 9 xác nhận replay của workflow hiện hành và thay Workflow Worker sau fan-out, sau khi một member hoàn tất và trong lúc đợi approval. Test authority xác nhận input ref bị thay làm join bị từ chối và durable `needs_reconciliation` được ưu tiên khi một member khác thất bại. [Worker recovery](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/ParallelRecoveryTests.cs) · [Authority và receipts](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/AuthorityAndReceiptTests.cs)
- Locked restore, Release build và formatter đều pass. Workflow Unit 90/90, Runtime Unit 49/49, Execution 73/73, Persistence 3/3 và Control Plane 19/19 cùng browser smoke đều pass. Root E2E với OpenIddict pass ở cả cấu hình mặc định và `--erp`. Các lượt kiểm thử dùng PostgreSQL và Temporal mới, model mock và dữ liệu connector thử nghiệm.
- Sau khi chuyển mặc định sang `dag-v5`, locked restore, Release build và formatter đều pass. Workflow Unit 90/90, Runtime Unit 49/49, Execution 73/73 và Control Plane 19/19 cùng browser smoke đều pass. Root E2E mặc định, `--erp` và cả sáu ca của demo refund đều pass với model mock và dữ liệu thử nghiệm.
- Bản hiện tại chỉ hỗ trợ `dag-v5` và đăng ký `DynamicWorkflow` dưới tên Temporal `wionagent.dynamic-workflow.v4`. Locked restore, Release build, formatter, Workflow Unit 91/91, Runtime Unit 49/49, Execution Integration 70/70 và root E2E mặc định đều pass. [Runbook chuyển phiên bản](../../deploy/postgres/README.md)

### Phase 10 — Giảm số lệnh SQL trong transaction còn lại

1. **PR 10a — Pure task completion.** Evaluator chạy ngoài transaction và trả JSON trong process. Journal khóa theo đúng thứ tự, recheck live grant/lease, validate output, lưu artifact, ghi step result và advance cursor trong một transaction. Giữ đường `Custom` theo compatibility cho tới khi chứng minh cùng semantics. Giữ external receipt và final step release là hai quyết định độc lập.
2. **PR 10b — Scoped reads.** Batch lấy immutable dependencies theo exact IDs tại cache miss. Chỉ dùng cache khi đã có `(project, deploymentId, digest)` từ trusted run binding. Batch các scoped artifact inputs của join/map; cân nhắc `UPDATE … RETURNING` cho dữ liệu đã cùng row ở bind phase. Giữ revocation, credential state, lease, grants và accounting là kiểm tra live tại đúng boundary. Đo trước khi thêm thay đổi schema hoặc tối ưu checkout RLS.
3. Kiểm chứng các lần revoke giữa evaluate/dispatch và release, retry sau commit và cancellation. Dùng lại `DeclarativePureTaskTests` để kiểm tra trạng thái bền vững ở điểm trước release, kể cả khi điểm ghi artifact đã chuyển vào transaction chung. [Step journal](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepJournal.cs) · [Pure task tests](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/DeclarativePureTaskTests.cs)

#### Nhật ký Phase 10

- Rule, Decision, Transform và Validation trả JSON trong Task Worker. Journal giữ project-policy lock trước run lock, kiểm tra lại lease và grant, rồi lưu artifact đã xác minh cùng step result và cursor. Retry trả lại receipt đã commit. Nếu attempt Phase 9 đã lưu artifact nhưng chưa ghi step result, attempt mới có thể dùng lại artifact khớp chính xác. Custom vẫn lưu qua đường cũ. HTTP/MCP và registered tool tiếp tục qua `IToolInvoker`, với bước commit receipt riêng trước release. [Pure evaluator adapter](../../src/ExecutionPlane/Runtime.Tasks/Rules/DeterministicTaskExecutor.cs) · [Journal](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepJournal.cs)
- Cache của activity dùng digest từ run row đã bind theo project/deployment và lease hiện hành. Cache miss đọc theo lô các version của workflow, capability, function và model cùng các pin liên quan. Các pin HTTP operation/connection được đọc theo lô riêng. Join/map đọc các artifact theo ID trong đúng project/run sau khi resolve source receipts. Bind dùng `UPDATE … RETURNING` để lấy trace parent. Plan và Temporal wire contract tiếp tục dùng `dag-v5` và `wionagent.dynamic-workflow.v4`. [Catalog](../../src/ExecutionPlane/Runtime.Infrastructure/Publication/PublishedCatalog.cs) · [Version reader](../../src/ExecutionPlane/Runtime.Infrastructure/Publication/PublishedVersionReader.cs) · [Projection](../../src/ExecutionPlane/Runtime.Infrastructure/Execution/Graph/ArtifactProjection.cs) · [Activity bind](../../src/ExecutionPlane/Runtime.Infrastructure/Authorization/RunActivityBindingStore.cs)

Đếm `pg_stat_statements.calls` theo role `wion_runtime` trên PostgreSQL 17.4 và Temporal mới. Reset thống kê trước mỗi kịch bản, chạy cùng test trên binary Phase 9 và Phase 10 trong hai stack riêng. Pure rule chạy ba run, Custom chạy hai nhánh reviewer, join/map chạy một flow parallel, HTTP chạy một lookup khai báo. [Pure rule](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/DeclarativePureTaskTests.cs) · [Custom và join/map](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/DynamicWorkflowTests.cs) · [HTTP](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/HttpToolGatewayTests.cs)

| Nhóm SQL | Pure rule | Custom | Join/map | HTTP |
| --- | ---: | ---: | ---: | ---: |
| Manifest, run digest, trace parent | 36 → 17 | 62 → 27 | 49 → 24 | 13 → 6 |
| Version, capability, HTTP operation pin | 15 → 9 | 34 → 22 | 42 → 22 | 14 → 8 |
| Đọc artifact | 12 → 9 | 30 → 30 | 26 → 24 | 4 → 4 |
| Ghi artifact | 6 → 6 | 8 → 8 | 8 → 8 | 2 → 2 |
| Đọc step row | 12 → 9 | 44 → 44 | 40 → 40 | 5 → 5 |
| Kiểm tra lease | 15 → 12 | 54 → 54 | 45 → 45 | 8 → 8 |
| Kiểm tra task grant | 9 → 9 | 0 → 0 | 0 → 0 | 5 → 5 |
| **Tổng các nhóm đã đo** | **105 → 71** | **232 → 185** | **210 → 163** | **51 → 38** |

Pure rule giảm một lượt đọc artifact, một lượt đọc step row và một lần kiểm tra lease cho mỗi run bằng cách bỏ transaction lưu output riêng. Số đo phản ánh số lần thực thi các nhóm câu SQL trên workload thử nghiệm với model mock và connector synthetic.

- Locked restore, Release build và formatter đều pass. Workflow Unit 91/91, Runtime Unit 50/50 và Execution Integration 74/74. Lượt regression cuối pass 24/24 trên PostgreSQL và Temporal mới, gồm revoke sau evaluate, cancellation, stale attempt, retry sau commit và artifact đã lưu từ attempt trước. Suite đầy đủ cũng kiểm tra replay qua Signal/Update và thay Workflow Worker trong lúc fan-out. [Pure task regressions](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/DeclarativePureTaskTests.cs) · [Temporal replay](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/TemporalNotificationTests.cs) · [Parallel recovery](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/ParallelRecoveryTests.cs)
- Root `bash tests/run-e2e.sh` và `bash tests/run-e2e.sh --erp` pass với OpenIddict, model mock và dữ liệu thử nghiệm. ERP smoke kiểm chứng một lần gửi sau duplicate admission, receipt bền vững và thu hồi quyền theo trạng thái live. [Root E2E](../../tests/run-e2e.sh)

### Phase 11 — Xác nhận scaling và rollout

1. Dùng hai container Workflow Worker/dispatcher trong deployment Workflow Control khi vận hành theo mô hình đóng gói ban đầu. Chạy workload hỗn hợp, tăng riêng Agent, Task và Workflow Control replicas. Xác nhận control queue xử lý approval/timer khi task execution bão hòa. Thử dispatcher offline sau API commit, cạnh tranh lease giữa các dispatcher replica, và restart control khi workflow đang chờ approval. Đo độc lập outbox age, delivery ACK latency và workflow `schedule-to-start` để chọn slots, replica count và thời điểm tách dispatcher.
2. Cập nhật tài liệu authoring và deploy theo plan version thực tế, kèm bảng số đo và giới hạn của mock. Với code đổi command history, dừng admission trước cutover, drain các run và chờ approval đang mở theo quy trình vận hành, dừng host cũ, rồi chạy migrator nếu phase thực sự có thay đổi schema trước khi bootstrap/khởi động host mới. Canary đường API → outbox → dispatcher → Temporal → cả hai activity queues trước khi mở admission lại. Giữ manifests và histories cũ để audit và recovery. [Cutover hiện tại](../V2.3.md#cutover-to-the-unified-task-route) · [Task Worker saturation test](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/TaskWorkerTests.cs) · [Dispatcher recovery tests](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/TemporalNotificationTests.cs)

## Nghiệm thu xuyên suốt

- Temporal workflow code chỉ lập lịch và xử lý dữ liệu xác định. PostgreSQL/provider/tool I/O chạy trong activity hoặc dispatcher. Project-policy lock đi trước run/model locks khi cùng transaction; transaction kết thúc trước external RPC.
- Mỗi phase xác nhận exact pinned behavior, tenant isolation, stale attempt rejection và artifact lineage. Phase đụng dispatch/settle còn xác nhận committed claim chỉ cấp một lần gửi, durable unknown outcome, ledger atomic và giữ nguyên giá đã pin.
- Unit và integration tests nằm tại plane hoặc thư viện sở hữu. Root `WionAgent.Execution.E2E.Tests` kiểm chứng contract thật giữa các plane. Regression lỗi vận hành assert durable outcomes trong suite sở hữu hành vi. Dùng mock demo và PostgreSQL/Temporal mới; báo rõ độ phủ mock và real-provider riêng.
- Chốt từng phase bằng diff files, bằng chứng test/replay, locked restore và số đo trước/sau tương ứng. Chạy runner của plane đổi trong mỗi PR. Chạy full-stack E2E khi đổi contract liên plane, Compose root hoặc trước release. Phase 9 cần replay gate riêng trước khi tích hợp.

### Quy ước C# khi triển khai

- Mỗi class có một trách nhiệm rõ. Handler trình bày theo thứ tự dễ đọc từ trên xuống, thường là tải dữ liệu, kiểm tra điều kiện, thực hiện hành vi, lưu kết quả rồi trả về. Dùng lại domain logic và store hiện có. Giữ các bước trong cùng transaction hoặc replay boundary khi sự liền mạch giúp người review kiểm chứng đúng thứ tự.
- Dùng 4 spaces, một statement mỗi dòng và braces trên dòng riêng, kể cả guard có một `return`. Dùng dòng trống giữa các bước. Khi phải xuống dòng đối với constructor, method hoặc lời gọi, đặt mỗi tham số hoặc đối số một dòng. Các bước LINQ nhiều stage như `.Where(...)` và `.FirstOrDefaultAsync(...)` cũng nằm trên các dòng riêng. Dùng tên biến mô tả ý nghĩa và log có cấu trúc ở mốc có giá trị vận hành.
- Mục tiêu **tối đa 200 dòng mỗi class và 50 dòng mỗi method**, tính dòng có code của phần viết tay và cộng các phần của `partial class`. Khi vượt ngưỡng, review theo trách nhiệm rồi tách nếu giúp code rõ hơn. PR ghi lý do nếu một transaction, workflow replay boundary hoặc operation liền mạch cần dài hơn. Generated code nằm ngoài ngưỡng review.
- `.editorconfig` giữ format và cấu hình gợi ý thêm braces. Formatter kiểm tra whitespace, còn review xác nhận kích thước, trách nhiệm và cách chia dòng của query/lời gọi. Áp dụng check cho file C# mới hoặc thay đổi trong phase hiện tại. [Repository rules](../../AGENTS.md#c-readability) · [EditorConfig](../../.editorconfig) · [.NET formatting](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-format)

```bash
dotnet format whitespace WionAgent.sln --no-restore --verify-no-changes --include path/to/ChangedFile.cs
```

### Lệnh chạy test đích

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests -c Release --no-build --no-restore
bash src/IdentityPlane/tests/run.sh
CONFIGURATION=Release bash src/ControlPlane/tests/run.sh
CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh
CONFIGURATION=Release bash src/Persistence/tests/run.sh
bash tests/run-e2e.sh
```

Đây là lệnh đích sau khi di chuyển suite. Trong quá trình chuyển, chạy các lệnh hiện hành cho phần chưa di chuyển. Các runner dùng Compose test stack riêng và cùng migration jobs của deployment. Dùng filter theo lớp test lúc làm từng phase, rồi chạy full E2E trước rollout. [Hướng dẫn test hiện hành](../../tests/README.md)
