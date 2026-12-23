# Onboarding Execution Plane

Execution Plane chạy một workflow nghiệp vụ đã được publish và chấp nhận chạy (admit). Control Plane ghi yêu cầu chạy vào PostgreSQL. Durable Dispatch giao lệnh cho Temporal. Temporal giữ lịch sử điều phối, lập lịch activity và quản lý timer. PostgreSQL giữ trạng thái nghiệp vụ có thẩm quyền, gồm vị trí hiện tại trong graph (cursor), kết quả đã ghi (receipt), artifact, quyết định duyệt và chi phí.

Plan hiện tại là `dag-v5`, chạy bằng workflow type `wionagent.dynamic-workflow.v4`. Một run dùng đúng deployment và manifest đã ghim lúc admission. Manifest chứa plan cùng các phiên bản dependency bất biến. [Plan version](../Workflow/Workflow.Definitions/Model/CompiledWorkflowPlan.cs) · [Temporal registrations](Runtime.Abstractions/Workflows/DynamicExecution.cs) · [Đặc tả refactor](../../docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR.md)

- [Kiến trúc, process và queue](#process-va-queue)
- [Luồng từ admission đến kết quả](#luong-tu-outbox-den-ket-qua)
- [Lần theo ví dụ refund](#vi-du-refund)
- [Đọc code và kiểm chứng](#doc-code-va-kiem-chung)

<a id="process-va-queue"></a>

## Kiến trúc, process và queue

```mermaid
flowchart TD
    CP["Control Plane<br/>Publish deployment và admit run"]
    DB[("PostgreSQL<br/>Run, outbox, lease, receipt, artifact, ledger")]
    T["Temporal Service<br/>History, task queues và timer"]
    P["Model provider<br/>Mock hoặc adapter đã cấu hình"]
    C["Connector<br/>HTTP, MCP hoặc tool đã đăng ký"]

    subgraph EP["Execution Plane"]
        D["DurableDispatch.Worker"]
        TW["Execution.Task.Worker"]
        AW["Execution.Agent.Worker"]
        WF["DynamicWorkflow"]
        CTRL["Control activities"]
        TR["TaskRuntime"]
        MAF["MafAgentRuntime"]
        MG["IModelGateway"]
        TG["IToolInvoker"]

        TW --> WF
        TW --> CTRL
        TW --> TR
        AW --> MAF
        TR -->|"Task có connector"| TG
        MAF -->|"Inference"| MG
        MAF -->|"Function chỉ đọc đã ghim"| TG
    end

    CP --> DB
    D <-->|"Claim, ACK và đối chiếu run"| DB
    D <-->|"IWorkflowEngine"| T
    T -->|"Workflow và task queue"| TW
    T -->|"Agent queue"| AW
    CTRL -->|"Plan, graph, approval và finalize"| DB
    TW -->|"Prepare và commit step"| DB
    AW -->|"Prepare, context và commit step"| DB
    MG <-->|"Model receipt và chi phí"| DB
    TG <-->|"Tool claim và receipt"| DB
    MG --> P
    TG --> C
```

`IToolInvoker` có DI wiring trong từng worker dùng nó và chạy trong scope của activity gọi. Dispatcher dùng `IWorkflowEngine` để start, gửi thông báo duyệt, cancel và kiểm tra trạng thái Temporal. [Dispatcher](Workers/DurableDispatch.Worker/DurableDispatchService.cs) · [Task wiring](Workers/Execution.Task.Worker/TaskWorkerComposition.cs) · [Agent wiring](Workers/Execution.Agent.Worker/Program.cs)

| Process mặc định | Pool | Queue family hoặc nguồn việc | Trách nhiệm |
| --- | --- | --- | --- |
| Durable Dispatch | `dispatch` | PostgreSQL outbox và run projection | Giao lệnh có thứ tự, ACK/retry, đối chiếu execution đã đóng. [Host](Workers/DurableDispatch.Worker/Program.cs) |
| Task Worker | `task` | `wionagent.workflow.v4` | Chạy `DynamicWorkflow` cùng control activities load plan, switch, join/map, approval và finish. [Host](Workers/Execution.Task.Worker/Program.cs) |
| Task Worker | `task` | `wionagent.task.v1` | Chạy một activity `wionagent.execute-task.v1`, chọn executor theo `TaskKind` đã ghim. [Activity](Workers/Execution.Task.Worker/Activities/TaskActivities.cs) |
| Agent Worker | `agent` | `wionagent.agent.v3` | Chạy `wionagent.execute-agent.v1`, MAF và các call đi qua gateway. [Activity](Workers/Execution.Agent.Worker/Activities/DynamicAgentActivities.cs) |

Các host dùng chung phục vụ project theo assignment của pool và shard. Task Worker tra assignment một lần mỗi chu kỳ. Hai poller của nó dùng chung Temporal client và PostgreSQL pool trong host, với giới hạn riêng cho workflow task, control activity và task activity. Tên queue thật có hậu tố `.{org:N}.{project:N}`. Scope local định sẵn giữ tên queue gốc. Khi rollback về topology tách host, `Execution.Workflow.Worker` poll workflow/control queue và `WION_TASK_QUEUES=execution` giới hạn Task Worker ở task queue. [Discovery](Runtime.Infrastructure/Authorization/ExecutionHostIdentity.cs) · [Pollers](Runtime.Temporal/Hosting/SharedTemporalWorkers.cs) · [Slots](Runtime.Temporal/Hosting/TaskPoolWorkerSlots.cs) · [Topology](Runtime.Abstractions/Execution/ExecutionTopology.cs) · [Workflow Worker](Workers/Execution.Workflow.Worker/Program.cs)

<a id="luong-tu-outbox-den-ket-qua"></a>

## Luồng từ admission đến kết quả

### 1. Admit run, giao lệnh start và load plan

```mermaid
sequenceDiagram
    participant CP as Control Plane
    participant DB as PostgreSQL
    participant D as Durable Dispatch
    participant T as Temporal
    participant W as Task Worker

    CP->>DB: Commit run, input artifact mã hóa và outbox start
    DB-->>CP: Admission đã commit
    Note over CP: API trả HTTP 202
    D->>DB: Claim lệnh start theo thứ tự, commit lease và fence
    D->>DB: Đọc và đối chiếu WorkflowStart đã lưu
    D->>T: Start theo Workflow ID ổn định
    opt Temporal báo workflow đã tồn tại
        D->>T: Describe và xác minh workflow type, memo wion_admission
    end
    par ACK giao lệnh
        D->>DB: ACK đúng delivery fence, bind temporal_run_id
    and Lập lịch workflow
        T->>W: Chạy DynamicWorkflow trên workflow queue
        W->>T: Lập lịch activity load plan
        T->>W: Giao activity wionagent.load-plan.v1
        W->>DB: Bind activity lease, xác minh admission và đọc plan đã ghim
        W-->>T: CompiledWorkflowPlan
    end
```

- `PostgresRunStore.AdmitDynamicAsync` ghi run, input artifact và lệnh `start` trong một transaction. `WorkflowStart` nằm ở `execution.runs.start_json`. Nếu entrypoint là fork, transaction cũng ghi activation của fork. API trả HTTP `202` khi admission đã commit. [HTTP entry point](../ControlPlane/Modules/Deployment/Deployment.Features/Features/Runs/AdmitRun/AdmitRun.Endpoint.cs) · [Admission](Runtime.Infrastructure/Admission/PostgresRunStore.cs)
- `PostgresOutbox.ClaimAsync` chỉ chọn lệnh đến hạn khi lệnh trước đó đã `sent`. Dispatcher gọi Temporal sau commit. `TemporalWorkflowEngine.StartAsync` đối chiếu exact admission và tái sử dụng mapping đã lưu. Workflow ID có dạng `wionagent/{org:N}/{project:N}/{run:N}`. ACK và activity đầu tiên có thể đến theo hai thứ tự, cùng xác nhận một `temporal_run_id` duy nhất. Lệnh hết cửa sổ giao có thể sang `dead`, với run còn active chuyển sang `needs_reconciliation`. [Outbox](Runtime.Infrastructure/Outbox/PostgresOutbox.cs) · [Temporal adapter](Runtime.Temporal/Dispatch/TemporalWorkflowEngine.cs) · [Binding store](Runtime.Infrastructure/Authorization/RunActivityBindingStore.cs)
- `DynamicPlanReader` đối chiếu exact `WorkflowStart` và đọc deployment bằng digest từ run đã bind. `PublishedCatalog` xác minh manifest và immutable pins. Cache theo project, deployment ID và digest chỉ giữ snapshot bất biến. Lease và quyền vẫn được kiểm tra live khi đọc. `DynamicWorkflow` kiểm tra plan version trước khi điều phối. [Plan reader](Runtime.Infrastructure/Execution/DynamicPlanReader.cs) · [Bound reader](Runtime.Infrastructure/Publication/BoundPublishedExecutionReader.cs) · [Catalog](Runtime.Infrastructure/Publication/PublishedCatalog.cs) · [Interpreter](Runtime.Temporal/Workflows/DynamicWorkflow.cs)

### 2. Bind activity, prepare, thực thi và commit step

`DynamicWorkflow` điều phối deterministic qua Temporal SDK. DB, model và tool I/O diễn ra trong activity hoặc dispatcher. Diagram dưới theo một node `task`, `agent` hoặc `switch`. Cả ba dùng `StepExecutionPipeline`. [Activity options](Runtime.Temporal/Workflows/DynamicActivityOptions.cs) · [Step pipeline](Runtime.Core/Execution/StepExecutionPipeline.cs)

```mermaid
sequenceDiagram
    participant T as Temporal
    participant A as ActivityScope
    participant S as StepExecutionPipeline
    participant DB as PostgreSQL
    participant X as TaskRuntime, IAgentRuntime hoặc switch

    T->>A: Giao activity với metadata của attempt
    A->>DB: Bind credential, exact run, queue, attempt và lease
    A->>S: Chạy trong DI scope đã bind
    S->>DB: Prepare, kiểm tra cursor, pin, input và receipt
    alt Có step receipt đã commit và khớp identity
        DB-->>S: StepResult đã ghi
    else Chuẩn bị thành công
        DB-->>S: PreparedStep
        S->>X: Thực thi ngoài transaction prepare
        X-->>S: Outcome và output nếu có
        S->>DB: Kiểm tra quyền khi release và xác minh output
        DB-->>S: Commit receipt và tiến độ graph
    end
    S-->>A: StepResult
    A->>DB: Release đúng lease trong cleanup
    A-->>T: Trả kết quả activity
```

- **Bind trước khi đọc input.** `ActivityScope` kiểm tra metadata thật từ SDK, gồm namespace, workflow ID/type, activity ID/type, queue và attempt. Nó mở DI scope riêng. `RunActivityAuthorizer` kiểm tra credential, assignment, run/manifest và route, rồi cấp lease có fence cho attempt. `BoundActivityContext` mang scope đã xác minh và trace parent. Heartbeat và cleanup thuộc lớp activity. [Activity scope](Runtime.Temporal/Activities/ActivityScope.cs) · [Authorizer](Runtime.Infrastructure/Authorization/RunActivityAuthorizer.cs)
- **Prepare quyết định replay hay thực thi.** `DynamicStepPreparation` xác minh cursor hoặc activation, node/capability pin và chuỗi nguồn của input. Retry hợp lệ trả receipt đã commit mà không gọi lại delegate. Lỗi bind/prepare dừng trước bước thực thi. [Preparation](Runtime.Infrastructure/Execution/DynamicStepPreparation.cs)
- **Commit kiểm tra lại authority.** `DynamicStepJournal` đối chiếu lease, attempt, cursor, grant và output/receipt theo loại node. Khi cần project-policy lock, journal lấy lock này trước run lock. Pure task ghi artifact, step result và cursor trong cùng transaction. Outcome không xác định có thể dẫn tới `needs_reconciliation`. Cancellation đi theo cơ chế Temporal, với terminal projection xử lý run còn active sau khi execution đóng. [Journal](Runtime.Infrastructure/Execution/DynamicStepJournal.cs) · [Release policy](Runtime.Infrastructure/Execution/StepReleasePolicy.cs) · [Output verification](Runtime.Infrastructure/Execution/StepOutputVerifier.cs)

Các node `join`, `map`, `approval` và `end` cũng bind qua `ActivityScope`, rồi vào transaction chuyên biệt của từng loại. [Control activities](Workers/Execution.Task.Worker/Activities/DynamicControlActivities.cs) · [GraphControlExecutor](Runtime.Infrastructure/Execution/Graph/GraphControlExecutor.cs)

### 3. Task, agent và ranh giới send-once

| Đường chạy | Điểm vào và output |
| --- | --- |
| Task thuần | `TaskRuntime` resolve `ITaskExecutor` theo `TaskKind` đã ghim. `DeterministicTaskExecutor` chạy Rule, Decision, Transform, Validation và trả JSON trong process để journal commit. [Registry](Runtime.Tasks/Execution/TaskExecutorRegistry.cs) · [Pure executor](Runtime.Tasks/Rules/DeterministicTaskExecutor.cs) |
| Task custom | `BusinessActivityExecutor` resolve handler read-only đã đăng ký qua Business SDK theo `HandlerKey`, xác minh descriptor/version và schema, rồi lưu output qua `IRunJsonArtifacts`. Journal kiểm tra ref khi release. [Business executor](Runtime.Tasks/BusinessActivities/BusinessActivityExecutor.cs) · [SDK registration](../SDK/Business.Sdk/Activities/BusinessActivityRegistration.cs) |
| Task dùng connector | `GovernedToolTaskExecutor` đưa HTTP, MCP và RegisteredTool qua `IToolInvoker`. Tool receipt xác nhận artifact để journal kiểm tra và release. [Tool task executor](Runtime.Tasks/Connectors/GovernedToolTaskExecutor.cs) |
| Agent | `IAgentRuntime` → `MafAgentRuntime` kiểm tra pin, policy và schema, rồi chạy session Microsoft Agent Framework (MAF). Context kết hợp dữ liệu đã ghim với ACL hiện hành, memory từ receipt hoàn tất, conversation snapshot và tool evidence khi có. Guardrails kiểm tra candidate trước khi journal kiểm tra receipt và release. [MAF runtime](Runtime.MAF/Runtime/MafAgentRuntime.cs) · [Context reader](Runtime.Infrastructure/Execution/Agents/PostgresAgentContextReader.cs) |

#### Model call và FinOps

`GatewayChatClient` đưa mọi inference qua `IModelGateway`. Agent thường dùng slot 0 cho kết quả. Với function chỉ đọc đã ghim, slot 0 tạo intent để middleware kiểm tra, `IToolInvoker` thực thi đúng function với input đã admit, rồi slot 1 dùng evidence từ tool receipt đã confirm. Mỗi slot có call ID và accounting riêng. [Chat guardrails](Runtime.MAF/Pipeline/Middleware/MafChatGuardrailMiddleware.cs) · [Function middleware](Runtime.MAF/Pipeline/Middleware/MafFunctionMiddleware.cs) · [Gateway chat client](Runtime.MAF/Pipeline/GatewayChatClient.cs)

```mermaid
sequenceDiagram
    participant A as GatewayChatClient
    participant G as ModelGateway
    participant DB as PostgreSQL
    participant P as IModelProvider

    A->>G: Model request theo slot và input ref đã ghim
    G->>DB: Xác minh scope, input, policy và đọc receipt
    alt Có receipt
        G-->>A: Replay theo fingerprint và trạng thái receipt
    else Đủ điều kiện claim mới
        G->>P: Prepare route và credential
        G->>DB: Đọc quote theo price version đã ghim
        G->>G: Lấy local capacity lease
        G->>DB: Recheck policy, claim permit, reserve và ghi ledger
        alt Đã có receipt hoặc claim bị từ chối
            G-->>A: Replay hoặc trả lỗi
        else Commit permit mới
            G->>DB: Recheck policy và context nếu có
            G->>P: Live preflight với đúng permit và credential
            alt Xác định dừng trước send
                G->>DB: Abort permit và giải phóng reserve
            else Bắt đầu send
                G->>P: SendAsync một lần ngoài transaction
                alt Có kết quả và commit receipt thành công
                    P-->>G: Candidate và usage
                    G->>DB: Ghi receipt và settle usage đã biết
                    G-->>A: Trả candidate ref hoặc lỗi đã xác định
                else Gửi hoặc xác nhận chưa rõ
                    G->>DB: Cố ghi unknown, giữ khoản dự phòng để đối soát
                end
            end
        end
    end
```

Model claim kiểm tra quyền model version ở cả platform, org và project, cùng điều kiện provider/credential ở boundary tương ứng. Reserve kiểm tra cap tháng trong transaction ghi claim và ledger. Settle dùng giá đã ghim và tháng UTC của claim. Receipt `Dispatching` hoặc `Unknown` chặn gửi lại. Guardrails và journal vẫn phải kiểm tra candidate trước khi chấp nhận step, kể cả khi đã ghi nhận usage. [Model gateway](Runtime.Models/Gateway/ModelGateway.cs) · [Send once](Runtime.Models/Gateway/ModelDispatch.cs) · [Provider router](Workers/Execution.Agent.Worker/Providers/ProviderRouter.cs) · [Model call store](Runtime.Infrastructure/FinOps/PostgresModelCallStore.cs)

#### Tool call và quyền mutation

```mermaid
sequenceDiagram
    participant C as Task executor hoặc MAF
    participant G as ToolInvoker
    participant DB as PostgreSQL
    participant X as Connector

    C->>G: Gọi với task đã prepare hoặc function chỉ đọc đã ghim
    G->>G: Prepare adapter theo pin và handler key
    G->>DB: Claim theo lease, input, grant và approval nếu là mutation
    alt Có receipt hoặc claim bị từ chối
        G-->>C: Trả output đã confirm, unknown hoặc lỗi
    else Commit permit mới
        G->>DB: Adapter gọi recheck quyền trước I/O
        opt Quyền còn hiệu lực
            G->>X: Gửi với action key ổn định ngoài transaction
            X-->>G: Kết quả connector
            G->>DB: Recheck quyền, commit confirmed receipt cùng artifact
        end
        alt Confirm thành công
            G-->>C: Trả artifact ref đã confirm
        else Permit chưa được xác nhận
            G->>DB: Cố ghi unknown để đối soát
            G-->>C: Báo outcome chưa xác định nếu caller còn chờ
        end
    end
```

`ToolInvoker` chọn keyed `IToolAdapter` theo `HandlerKey`. `ToolCallStore` xác minh identity và fingerprint khi replay. Với mutation, `MutationPolicy` kiểm tra đúng cạnh đã được duyệt và đúng input đã được duyệt. Sau claim, receipt `dispatching` hoặc `unknown` đi theo đường đối soát. Model và tool quản lý permit/receipt theo hai giao thức riêng. [Tool invoker](Runtime.Tools/Gateway/ToolInvoker.cs) · [Tool authority](Runtime.Infrastructure/ToolCalls/ToolCallAuthority.cs) · [Tool call store](Runtime.Infrastructure/ToolCalls/ToolCallStore.cs) · [Mutation policy](Runtime.Infrastructure/ToolCalls/Policies/MutationPolicy.cs)

### 4. Fan-out, chờ duyệt và kết thúc

Khi đến fork, admission hoặc `RunGraphProgress` đã ghi `ParallelActivation` với input của nhóm và đặt cursor PostgreSQL ở join. `DynamicWorkflow` lập lịch các member theo thứ tự đã ghim và chờ tất cả qua `Workflow.WhenAllAsync`. Lỗi activity thông thường của một member vẫn để join chạy kiểm tra receipt. Cancellation tiếp tục lan theo Temporal. `ParallelJoin` đọc receipt theo lô, xác minh membership, pin và input. Với các receipt hợp lệ, nhánh lỗi chưa xác định có ưu tiên `needs_reconciliation`. Thiếu hoặc sai receipt khiến join từ chối. `ArtifactProjection` tạo output join/map theo mapping và schema đã ghim. [Graph progress](Runtime.Infrastructure/Execution/Graph/RunGraphProgress.cs) · [Activation](Runtime.Infrastructure/Execution/Graph/ParallelActivation.cs) · [Join](Runtime.Infrastructure/Execution/Graph/ParallelJoin.cs) · [Projection](Runtime.Infrastructure/Execution/Graph/ArtifactProjection.cs)

```mermaid
sequenceDiagram
    participant O as Control Plane
    participant DB as PostgreSQL
    participant D as Durable Dispatch
    participant T as Temporal workflow
    participant A as Control activity

    T->>A: Open approval
    A->>DB: Ghi gate và deadline theo đồng hồ DB
    A-->>T: Trả trạng thái gate và deadline
    Note over T: ApprovalWait chờ timer hoặc thông báo
    alt Có quyết định trước deadline
        O->>DB: Commit quyết định và outbox notification
        D->>DB: Claim và đọc ApprovalNotice
        D->>T: Gửi Signal hoặc Update tới đúng Temporal Run ID
    else Timer đến hạn
        T->>T: Đánh thức workflow
    end
    T->>A: Resolve approval
    A->>DB: Đọc quyết định hoặc ghi timeout nếu đã đến hạn và chưa có quyết định
    A-->>T: Trả nhánh đã ghim khi gate được giải quyết
```

Signal `approval-notified` và Update `approval-notify-ack` chỉ mang `NodeId` và `CommandId`. Update dùng command ID làm ID ổn định. Thông báo đánh thức workflow. Resolve activity đọc quyết định đã commit từ DB, có thể tiếp tục chờ nếu gate còn mở. Dispatcher ACK sau RPC thành công, độc lập với lúc Resolve ghi kết quả. Cancel có luồng outbox riêng. Control Plane commit `cancel_requested` cùng lệnh cancel, rồi dispatcher yêu cầu hủy đúng execution đã map. [Approval wait](Runtime.Temporal/Workflows/ApprovalWait.cs) · [Approval commands](Runtime.Infrastructure/Execution/Approvals/ApprovalCommandStore.cs) · [Approval executor](Runtime.Infrastructure/Execution/Approvals/ApprovalNodeExecutor.cs) · [Cancel](Runtime.Infrastructure/Admission/PostgresRunStore.Lifecycle.cs)

- **Business output được chấp nhận tại end node.** `DynamicRunFinalizer` xác minh source artifact, lease, deployment và quyền context khi áp dụng. Nó commit end receipt, run `completed` và accepted output cùng transaction. Conversation memory, nếu plan dùng và còn consent hợp lệ, được cập nhật tại đây bằng kiểm tra revision (CAS). API chỉ trả accepted JSON khi run và output ref khớp trạng thái đã commit. [Finalizer](Runtime.Infrastructure/Execution/Finalization/DynamicRunFinalizer.cs) · [Conversation memory](Runtime.Infrastructure/Execution/Agents/ConversationMemory.cs) · [Accepted output](Runtime.Infrastructure/Admission/PostgresRunStore.Projection.cs)
- **Dispatcher đối chiếu run còn active.** Dispatcher lấy projection lease riêng và inspect đúng Temporal execution. Nếu Temporal đã đóng mà run DB còn active, tool receipt/step chưa xác định, budget hold còn mở hoặc Temporal `Completed` dẫn tới `needs_reconciliation`. Các trường hợp còn lại được chiếu sang `canceled` hoặc `failed` theo trạng thái. [Terminal projection](Runtime.Infrastructure/Outbox/PostgresOutbox.Projection.cs)

<a id="vi-du-refund"></a>

## Lần theo ví dụ refund

Ví dụ `refund-parallel-approval` đi qua cả ba queue family. Đọc theo thứ tự node dưới đây và đối chiếu từng bước với Temporal history và receipt trong PostgreSQL. Ba end node cùng lấy output từ `project-result`. Nhánh `rejected` và `expired` vẫn có thể đưa run DB tới `completed`, với business outcome lần lượt là `rejected` và `approval-timeout`. [Workflow YAML](../../definitions/workflows/refund-parallel-approval.yaml) · [End result](Runtime.Core/Finalization/RunCompletion.cs)

```mermaid
flowchart TD
    I["Input artifact"] --> L["lookup · task queue"]
    L --> F["fan-out · workflow điều phối"]
    F --> A["advisor · agent queue"]
    F --> R["reviewer · agent queue"]
    A --> J["merge · join trên workflow queue"]
    R --> J
    J --> M["project-result · map"]
    M --> G{"review-gate · approval"}
    G -->|"approve"| Y["approved"]
    G -->|"reject"| N["rejected"]
    G -->|"timeout"| E["expired"]
```

<a id="doc-code-va-kiem-chung"></a>

## Đọc code và kiểm chứng

| Đang tìm gì | Bắt đầu từ |
| --- | --- |
| Registry và contract dùng chung | `Runtime.Abstractions` giữ execution identity, scope, payload và các port. `Runtime.Temporal` giữ interpreter, đăng ký wire, activity binding, engine adapter và polling. [Runtime contracts](Runtime.Abstractions) · [Temporal](Runtime.Temporal) |
| Transaction chuẩn bị và commit step | `Runtime.Core` điều phối qua `IStepPreparation` và `IStepCompletion`. `Runtime.Infrastructure` triển khai chúng, giữ SQL, scoped authority, immutable snapshot và các transaction đặc thù. [Core](Runtime.Core) · [DI wiring](Runtime.Infrastructure/DependencyInjection.cs) |
| Feature task, agent hoặc connector | `Runtime.Tasks` điều phối executor, `Runtime.MAF` điều phối agent, `Runtime.Models` giữ model gateway và `Runtime.Tools` giữ tool gateway. Đọc composition root trong `Workers/` để biết implementation nào đang chạy. [Sơ đồ thư mục](architecture.md#source-layout) · [Legacy source map](../../docs/refactoring/legacy-execution-plane/README.md) |

Khi trace, dùng ID và trạng thái để nối hai hệ thống. Giữ prompt, memory, credential và artifact JSON ngoài log. [Stable identities](Runtime.Abstractions/Execution/ExecutionIdentity.cs) · [Quy tắc repository](AGENTS.md)

| Điểm dừng | Dữ liệu cần đối chiếu |
| --- | --- |
| Đã admit nhưng Temporal chưa start | `(org, project, run_id)`, deployment ID và manifest digest ở `execution.runs`. Kiểm tra command ID, thứ tự và delivery fence ở `execution.outbox`. |
| Activity từ chối hoặc bị retry | Workflow ID, `temporal_run_id`, queue, node/invocation ID, activity ID, attempt và fence. Kiểm tra `execution.activity_leases`, `execution.step_executions` và activation nếu có fork. |
| Model/tool timeout hoặc run cần đối soát | Model call ID theo slot, model permit fence và tool action identity. Kiểm tra `execution.model_calls`, `execution.tool_calls` và `execution.usage_ledger` để xác định receipt và khoản dự phòng. |
| Temporal đã đóng nhưng API chưa có output | Kiểm tra run status, end receipt và accepted artifact ref trong PostgreSQL. Đối chiếu trạng thái của exact Temporal execution mà dispatcher đã inspect. |

| Hành vi cần kiểm chứng | Integration test |
| --- | --- |
| Dispatcher offline, tranh lease hoặc Signal đến trước quyết định DB | [TemporalNotificationTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/TemporalNotificationTests.cs) |
| Replay và cutover giữa lúc fan-out hoặc chờ approval, gồm cancel | [ParallelRecoveryTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/ParallelRecoveryTests.cs) · [TaskWorkerCutoverTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/TaskWorkerCutoverTests.cs) |
| Sai queue/project/lineage, stale attempt, rollback và replay receipt | [AuthorityAndReceiptTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/AuthorityAndReceiptTests.cs) · [StepLifecycleTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/StepLifecycleTests.cs) · [DeclarativePureTaskTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/DeclarativePureTaskTests.cs) |
| HTTP credential rotation và revoke trước confirm, agent function và slot 1, ngân sách khi fan-out | [HttpToolGatewayTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/HttpToolGatewayTests.cs) · [AdvancedAgentTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/AdvancedAgentTests.cs) · [BudgetAndFaultTests](tests/WionAgent.Execution.IntegrationTests/Scenarios/BudgetAndFaultTests.cs) |

Chạy từ repository root. Runner dùng PostgreSQL và Temporal dành riêng cho test, model mock và connector thử nghiệm. Bỏ `--filter` để chạy cả runtime unit suite và execution integration suite. [Hướng dẫn chạy](README.md#test-independently) · [Test runner](tests/run.sh)

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore
CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh --filter FullyQualifiedName~TaskWorkerCutoverTests
```

Khi thay đổi host, queue hoặc tên workflow/activity, kiểm tra replay của history cũ và drain host trước khi đổi topology. Triển khai platform migration trước khi khởi động worker mới. [Temporal compatibility](../../docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR.md#13-temporal-compatibility-and-rollout) · [Database rollout](../../deploy/postgres/README.md)
