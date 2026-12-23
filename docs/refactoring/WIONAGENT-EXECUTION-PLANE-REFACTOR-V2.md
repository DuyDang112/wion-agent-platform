# WionAgent | Execution Plane Refactor V2

**Đánh giá kiến trúc, đặc tả cho Codex, kiểm thử và phát hành theo phase**

23/12/2026 · Phạm vi `src/ExecutionPlane/` và các test liên quan · Bản đề xuất để triển khai

**Khuyến nghị** — Giữ topology hiện tại và các giao thức ghi dữ liệu đã có. Bắt đầu bằng kiểm thử những thời điểm worker có thể chết giữa hai lần ghi. Sau đó rút ngắn đường gọi trong từng thành phần, ưu tiên `StepExecutionPipeline`, dispatch và hai gateway. Chỉ tối ưu throughput sau khi đo được nơi gây chờ. Tiêu chí thành công là dễ lần theo một run, có ít nơi quyết định cùng một quy tắc và có thể phục hồi an toàn khi mất kết nối.

**Độ tin cậy của đánh giá** — Nguồn chính là `onboarding(1).md` gồm 315 dòng do bạn cung cấp. Đối chiếu với kế hoạch Execution Plane cũ, quy ước Control Plane và `AGENTS.md` của Control Plane. Không có checkout C# mới, SQL, history Temporal, telemetry hay kết quả CI đi kèm. Các chỉ dẫn dạng “kiểm tra” là giả thuyết cần chứng minh ở E0. Không coi tên test trong tài liệu là bằng chứng đã pass. Không áp dụng nguyên trạng nhận xét từ bản preview cũ cho checkout mới.

[Đánh giá](#review) · [Ranh giới](#owners) · [Recovery](#recovery) · [C#](#style) · [Test](#tests) · [Kế hoạch](#roadmap) · [Prompts](#prompts) · [Release](#release)

## Cách đưa vào repository

- Giữ tài liệu refactor cũ cho lịch sử quyết định. Đặt bản này ở `docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md`. E0 xác minh đường dẫn và cập nhật liên kết onboarding nếu cần.
- File `AGENTS.md` đi kèm dành cho `src/ExecutionPlane/`. Nếu đã có file, hợp nhất theo marker `BEGIN/END WIONAGENT EXECUTION PLANE RULES`. Giữ các rule hiện hữu về bảo mật, lock, SDK, CI và test. Không chép đè file của Control Plane hoặc root.
- Nếu làm việc từ root, thêm vào hướng dẫn root một dòng yêu cầu đọc `src/ExecutionPlane/AGENTS.md` trước khi sửa Execution Plane, các test tương ứng hoặc shared persistence liên quan. Đọc thêm các quy tắc cục bộ tại nơi sửa.
- Bắt đầu bằng prompt E0. Mỗi phase có thể gồm nhiều PR nhỏ. Một PR chỉ thay một ranh giới hành vi. Nếu code đã đáp ứng, thêm bằng chứng hoặc test còn thiếu rồi chuyển tiếp. Không buộc mỗi phase phải sinh thay đổi production.

<a id="review"></a>

## 1. Đánh giá kiến trúc hiện tại

### 1.1 Những việc đã được phản ánh trong onboarding

| Bằng chứng trong onboarding mới | Đánh giá | Quyết định |
|---|---|---|
| Dòng 58–67. Dispatcher dùng `IWorkflowEngine`. Task Worker có hai poller dùng chung client và pool. Agent Worker riêng | Đã có phân tách orchestration, task và inference. Chia sẻ pool có thể gây chờ khi tải tăng | Giữ ba process mặc định. Đo mức chờ giữa hai nhóm công việc. Bảo toàn host rollback |
| Dòng 103–105. Admit qua module Deployment. Outbox có thứ tự. Catalog cache theo project, deployment, digest | Quyền kiểm soát workflow và dữ liệu đã phân vai rõ | Không thêm bus, bản sao manifest hoặc cache grant. Xác minh binding cạnh tranh |
| Dòng 109–141, 288. `ActivityScope`, `IStepPreparation`, `IStepCompletion` và pipeline có mặt | Điểm mở rộng hợp lý cho task, agent, switch | Giữ pipeline. Đọc implementation thực trước khi đổi tên journal, xóa interface hay tách class |
| Dòng 147–154. Phân loại task, SDK read-only, connector và MAF đã hoạt động theo mô tả | Có sẵn chỗ thêm task/executor. Tool của MAF dùng evidence riêng | Mở rộng qua registry hiện tại. Không thêm worker riêng cho từng task hoặc agent role |
| Dòng 193, 225. Hai giao thức model/tool có permit và receipt riêng | Cùng có I/O nhưng cost và approval khác nhau | Chỉ chia sẻ thành phần thuần, ví dụ đo thời gian đã lọc dữ liệu. Giữ hai state machine riêng |
| Dòng 229–258. Join, approval, finalization và projection có transaction riêng | Có nhiều bước xác minh hợp lý vì thời điểm quyết định khác nhau | Giảm chỗ lặp quyết định thuần. Bảo toàn việc đọc lại quyền tại từng thời điểm |
| Dòng 300–315. Có runner, nhóm test và hướng dẫn cutover | Có điểm bắt đầu để chốt baseline | Kiểm tra từng test có thật sự tái hiện mất ACK, crash và stale fence hay chưa |

**Kết luận về bản refactor trước** — Ba mục từng được đề xuất là tách dispatcher qua port, gộp workflow/control vào Task Worker và dùng pipeline chung nay đã xuất hiện trong onboarding. Loại chúng khỏi backlog xây mới. `DynamicStepJournal` có thể tiếp tục mang tên hiện tại khi tên phản ánh đúng trách nhiệm. Không đổi chỉ để khớp sơ đồ cũ.

### 1.2 Thứ tự ưu tiên theo hậu quả nếu sai

| Mức | Điều cần chứng minh | Nguy cơ nếu sai | Bằng chứng tối thiểu |
|---|---|---|---|
| P0 | Sau khi send, mất ACK/confirm không dẫn đến gửi lại | Mutation lặp, tính phí hai lần, mất khoản giữ | Bộ đếm ở fake provider, receipt, ledger, replay sau kill |
| P0 | Hai attempt không cùng có quyền commit | Ghi đè kết quả, tiến cursor hai lần | Hai connection, takeover lease, stale commit và cleanup bị từ chối |
| P0 | ACK start và first bind hội tụ về đúng Temporal Run ID | Điều khiển nhầm execution hoặc bỏ run | Cả hai thứ tự, ID trái ngược, start trùng, projection đúng execution |
| P0 | Temporal đóng khi DB còn active | API báo thành công giả, mất dữ liệu hoặc memory ghi sai | Chạy cạnh tranh finalizer và projection. Truy vấn lại DB, xác minh accepted output |
| P1 | Quyền, pin, context và receipt được xác minh ở đúng thời điểm | Rò dữ liệu sau revoke hoặc loại nhầm replay hợp lệ | Revoke ở từng mốc sau prepare, sau claim, trước confirm, trước release |
| P1 | Workflow/control còn tiến triển khi task bão hòa | Approval, cancel, join và timer bị trễ | Lịch sử queue, slot, pool wait, DB lock và p95/p99 control khi tải nền cao |
| P2 | Có thể thêm một executor mà không đổi dispatcher và graph interpreter | Sửa lan nhiều project | Thử thêm một implementation test-only cho extension point đã có, ghi nhận file cần đổi |

Các mức này là thứ tự review. Chưa xác nhận lỗi đang tồn tại. Không gán điểm production readiness khi chưa có dữ liệu.

<a id="owners"></a>

## 2. Kiến trúc đích và trách nhiệm

### 2.1 Bản đồ thực thi cần giữ

```mermaid
flowchart TD
    A["Deployment · AdmitRun"] --> B["PostgreSQL · run, input, outbox"]
    B --> C["Durable Dispatch"]
    C --> D["Temporal · DynamicWorkflow"]
    D --> E["Task Worker · control"]
    D --> F["Task Worker · task"]
    D --> G["Agent Worker · MAF"]
    E -->|"switch"| H["StepExecutionPipeline"]
    E -->|"join, map, approval, end"| I["Transaction riêng"]
    F --> H
    G --> H
    H --> J["Prepare hoặc replay"]
    J -->|"đã commit"| K["Trả receipt đã xác minh"]
    J -->|"cần thực thi"| L["Task, agent hoặc switch"]
    L --> M["Xác minh và commit step"]
```

Sơ đồ giản lược. Mọi activity đều phải bind qua `ActivityScope` trước khi đọc input. I/O model/tool đi qua gateway tương ứng. Cả transaction chuyên biệt và commit step đều dùng PostgreSQL. Temporal lưu history và timer. Mọi kết luận về kết quả nghiệp vụ căn cứ vào DB đã commit.

### 2.2 Giữ nguyên project, rút gọn đường đi bên trong

| Vùng source | Trách nhiệm cần giữ | Chỉ thay khi có bằng chứng |
|---|---|---|
| `Runtime.Abstractions` | ID, scope, payload, port qua assembly, contract được host/SDK dùng | Loại type chết sau khi kiểm tra DI, keyed registration, reflection, consumer, serialization và history |
| `Runtime.Core/Execution` | Thứ tự prepare → replay hoặc execute → completion | Inline wrapper chỉ chuyển tiếp. Không kéo SQL hay SDK vào Core |
| `Runtime.Temporal/Workflows` | Điều phối deterministic, activity options, timer, wait | Tách hàm thuần nếu command order, ID, payload, timer và exception semantics được replay xác nhận |
| `Runtime.Temporal/Activities` | Metadata SDK, bind, DI scope, heartbeat, cancellation và cleanup | Đưa phần bọc lặp đúng nghĩa về `ActivityScope`. Giữ lifetime per attempt |
| `Runtime.Infrastructure` | Authority, persistence, locks, claims, journal, projections | Nhóm theo owner transaction. Tách phép tính thuần có test. Không bẻ một transaction thành nhiều commit |
| `Runtime.Tasks` | Resolve theo `TaskKind`, executor thuần, SDK, connector | Validate registry một lần khi compose nếu bất biến. Quyền thực thi vẫn live |
| `Runtime.MAF` | Context, schema, model slot, function và guardrail | Bỏ mapping trùng khi đầu vào giống hệt. Không tạo đường trực tiếp đến provider |
| `Runtime.Models` và `Runtime.Tools` | Hai gateway, permit, preflight, send và confirm | Dùng chung telemetry, codec thuần nếu thật sự tương đương. Không gộp workflow xử lý lỗi |
| `Workers/*` | Composition, cấu hình pool và host lifecycle | Hợp nhất registration giống hệt khi cùng role và lifetime. Không hợp nhất credential của worker |
| Shared Data và Migrations | Mapping vật lý, scope, migration và rollout chung | Giữ ngoài cả hai plane. Schema change là PR riêng, có compatibility và upgrade test |

**Quy tắc áp dụng từ Control Plane** — Vẫn dùng Result, C# format, test thật, manual mapping, dependency rõ và dữ liệu dùng chung. Tổ chức Execution theo luồng nghiệp vụ trong project đang có. Đưa invariant thuần vào type có hành vi khi hữu ích. Không bắt buộc mỗi activity có endpoint, validator, handler interface, aggregate hoặc repository.

### 2.3 Danh mục quyết định về abstraction

| Thành phần hiện tại | Quyết định mặc định | Tiêu chí kiểm chứng |
|---|---|---|
| `IWorkflowEngine` | Giữ | Cách ly dispatcher khỏi SDK. Start, notify, cancel và inspect đúng identity |
| `IStepPreparation`, `IStepCompletion` | Giữ | Cho Core gọi Infrastructure mà không tham chiếu ngược. Kiểm tra DI thật và test replay |
| `IAgentRuntime`, `ITaskExecutor`, `IToolAdapter`, `IModelProvider` | Giữ port mở rộng | Test selection bằng key/version, thiếu key phải bị từ chối, không fallback ngầm |
| `IModelGateway`, `IToolInvoker` | Giữ riêng | Là nơi bắt buộc đi qua policy, permit, receipt và kiểm soát side effect |
| `PublishedCatalog` và `BoundPublishedExecutionReader` | Phân biệt snapshot và quyền live | Cache hit sau revoke vẫn không cấp quyền mới |
| Wrapper một implementation | Xét inline | Chỉ chuyển tiếp, không chứa policy, lifetime, transaction, retry, trace, SDK hoặc dependency inversion |
| Class nhiều trách nhiệm | Xét tách | Tách quyết định thuần khỏi I/O, giữ owner ghi duy nhất. Có test độc lập trước/sau |

Một interface có một implementation vẫn hợp lý nếu nó giữ chiều phụ thuộc. Trước khi xóa type, ghi rõ callers, consumer ngoài assembly, lý do, test và cách hoàn tác. Không đặt KPI số class/interface bị xóa.

### 2.4 Ví dụ giảm độ phức tạp có thể đo

1. **Binding engine run.** Tìm cả nhánh ACK và first activity. Nếu chúng so khớp identity bằng hai bộ logic khác nhau, dùng chung một quyết định thuần hoặc cùng primitive conditional-write khi điều kiện cho phép. Hai bên vẫn phải tự chứng minh delivery fence hoặc activity authority. Không dùng read-then-update thiếu điều kiện.
2. **Release.** Trong `DynamicStepJournal`, tìm đoạn vừa đọc DB, chọn output, kiểm quyền và tính next cursor. Nếu đã có `StepReleasePolicy` và `StepOutputVerifier`, giao logic đúng cho chúng. Journal giữ lock, recheck và commit. Nếu policy phụ thuộc dữ liệu live, đọc trong transaction hiện có.
3. **Reconciliation.** Nếu dispatcher và projection tự diễn giải cùng một factual state, tách bảng quyết định thuần cho terminal projection. Model hold, tool receipt và graph outcome vẫn do owner gốc xác nhận. Không suy luận từ tên exception.
4. **Registration.** Nếu hai worker đăng ký cùng adapter, kiểm tra role, lifetime, policy và credential trước khi dùng extension chung. Không di chuyển mọi registration vào một service locator.
5. **Đo thay đổi.** Với một scenario, ghi chuỗi method thực, số wrapper không làm gì, số nơi quyết định cùng quy tắc, SQL round trip, lock time và file phải sửa. PR dọn dẹp cần chứng minh ít nhất một điểm đơn giản hơn hoặc một nguy cơ được loại bằng test, không làm yếu invariant.

<a id="recovery"></a>

## 3. Hợp đồng hành vi và phục hồi

### 3.1 Những giá trị không được thay đổi trong PR dọn dẹp

| Loại | Baseline theo onboarding |
|---|---|
| Plan và workflow type | `dag-v5`, `wionagent.dynamic-workflow.v4` |
| Queue family | `wionagent.workflow.v4`, `wionagent.task.v1`, `wionagent.agent.v3` |
| Queue scope | Hậu tố `.{org:N}.{project:N}`. Scope local định sẵn giữ tên gốc |
| Activity đã nêu | `wionagent.load-plan.v1`, `wionagent.execute-task.v1`, `wionagent.execute-agent.v1`. E0 lấy đầy đủ tên control từ registration |
| Workflow ID | `wionagent/{org:N}/{project:N}/{run:N}`. Kiểm tra workflow type, memo `wion_admission` và exact Temporal Run ID |
| Approval | Signal `approval-notified`, Update `approval-notify-ack`, payload `NodeId` và `CommandId`. Update ID ổn định theo command |
| Định danh khác | Cách sinh invocation ID, action key, call ID theo slot, command ID, fingerprint, digest, scope và artifact ref lấy từ code thật |

Kiểm tra toàn bộ serialization, converters, wire defaults, activity ID, retry policy, timeout và exception mapping ở E0. Một thay đổi cần version mới phải đi theo kế hoạch tương thích độc lập. Không sửa history để replay qua.

### 3.2 Phân biệt ba loại replay

| Cơ chế | Căn cứ | Việc được phép | Điều bị cấm |
|---|---|---|---|
| Temporal history replay | History và workflow code tương thích | Tái dựng trạng thái điều phối | Chạy SQL, provider, random hoặc wall clock thường trong workflow |
| Retry activity sau step commit | Attempt được bind hợp lệ, receipt trùng identity và lineage | Trả lại đúng step result theo policy | Chạy lại delegate, ghi thêm cursor hoặc artifact |
| Retry sau external call nhưng trước step commit | Receipt model/tool, fingerprint, trạng thái permit và quyền dùng kết quả | Dùng lại evidence hợp lệ hoặc đi đối soát | Cấp send mới chỉ vì lease cũ hết hoặc activity bị retry |

**Lease** cấp quyền có thời hạn. **Fence** là giá trị để DB từ chối writer cũ sau takeover. **Permit** ghi nhận quyền thực hiện một external call cụ thể. **Receipt** ghi lại trạng thái hoặc kết quả. Thay attempt không thay định danh nghiệp vụ của cùng action.

### 3.3 Ma trận điểm lỗi bắt buộc

| ID | Chèn lỗi tại | Hành vi phải chứng minh sau restart | Dữ liệu quan sát |
|---|---|---|---|
| R01 | Trước commit admission gồm fork | Không có run, input, start hoặc activation dở. Chưa trả 202 | Run, artifact, outbox, activation |
| R02 | Temporal start thành công rồi dispatcher chết trước ACK | Redelivery đối chiếu đúng workflow, type, memo và exact run. Không tạo execution nghiệp vụ thứ hai | History, mapping, delivery fence |
| R03 | Activity bind trước ACK hoặc ACK trước bind | Cùng ID hội tụ. ID khác bị từ chối. ACK cũ không ghi đè | Mapping, claim, lease |
| R04 | Attempt A hết lease, B được cấp fence mới | A không thể commit hoặc release lease của B. Chỉ một receipt hợp lệ | Affected rows, cursor, lease |
| R05 | Pure step đã commit, mất response | Retry trả cùng result và output ref. Không chạy lại executor | Số invocation, artifact, graph progress |
| R06 | Model đã claim, chứng minh dừng trước khi send | Chỉ abort permit và release reserve theo protocol có bằng chứng. Không ghi usage giả | Provider count 0, reserve, ledger |
| R07 | Provider nhận request, lỗi trước confirm hoặc khi ghi unknown | Giữ trạng thái chặn resend kể cả chỉ còn Dispatching. Model giữ liability chưa rõ | Request counter, permit, receipt, ledger |
| R08 | Model đã settle nhưng guardrail từ chối hoặc journal chưa commit | Usage đã biết vẫn ghi đúng một lần. Không publish candidate bị từ chối | Slot, usage ledger, step và accepted output |
| R09 | Tool mutation có approval nhưng input hoặc cạnh thay đổi | Từ chối trước send. Nếu quyền bị thu hồi sau send thì không release trái phép và không tự gửi lại | Input fingerprint, action key, call count, artifact |
| R10 | Tool đã confirm, crash trước step commit | Replay kiểm đúng fingerprint và quyền. Không thêm mutation hoặc artifact đã confirm thứ hai | Tool receipt, ref, step result |
| R11 | Một nhánh fan-out lỗi, nhánh khác outcome chưa rõ | Join kiểm tập receipt và ưu tiên đối soát khi tập hợp hợp lệ. Thiếu/sai receipt bị từ chối | Activation, membership, lineage, join result |
| R12 | Signal đến trước quyết định, lặp Update hoặc chạy đua deadline | Gate dựa trên DB và đồng hồ DB. Chỉ một quyết định cuối. ACK không tự chọn nhánh | Gate, command ID, outbox, history |
| R13 | Cancel và confirm cạnh tranh | Cancel nhắm đúng execution. Outcome sau send không tự thành “chưa gửi”. Không báo thành công khi thiếu end commit | Exact Run ID, receipt, projection |
| R14 | Finalizer và terminal projection cùng chạy | Finalizer commit trọn bộ hoặc rollback. Projection không đè terminal state đã commit | End receipt, output ref, status, memory revision |
| R15 | Temporal Completed nhưng DB active hoặc còn hold/unknown | Không tổng hợp accepted JSON. Đưa về `needs_reconciliation` theo rule hiện hành | Projection lease, state, hold, receipt |
| R16 | Đổi consent hoặc revision memory ngay trước finalization | Không ghi memory khi thiếu consent hoặc CAS thất bại. Kiểm chứng behavior run theo baseline | Consent, revision, end receipt và output |

Không cam kết exactly-once cho hệ thống ngoài. Điều có thể kiểm thử là không tự phát lệnh gửi thứ hai khi kết quả chưa rõ, commit có điều kiện và có đường đối soát. Nếu provider không có lookup đáng tin cậy, chuyển xử lý thủ công theo quyền được cấp.

### 3.4 Sổ kiểm tra transaction

| Owner | Trong transaction | Ngoài transaction |
|---|---|---|
| `PostgresRunStore.AdmitDynamicAsync` | Scope, run, input mã hóa, start và activation khi cần | HTTP 202 sau commit. Không gọi Temporal trực tiếp |
| `PostgresOutbox` | Claim có thứ tự, lease và fence. ACK/retry trong transaction sau, đúng fence | Start, notify, cancel, inspect |
| `DynamicStepPreparation` | Cursor hoặc activation, pin, lineage, lease, replay hoặc chuẩn bị attempt | Chạy executor sau khi transaction đóng |
| `DynamicStepJournal` | Authority, lock theo thứ tự, receipt, pure artifact nếu có và graph progress | Không gọi provider từ journal |
| Model store | Claim + reserve + ledger cùng transaction. Settle hoặc abort theo protocol riêng | Chuẩn bị route, capacity, preflight và send theo thứ tự hiện hữu |
| Tool store | Claim cùng grant/approval. Confirm cùng artifact sau recheck | Adapter gọi connector bằng action key ổn định |
| Gate và finalizer | Ghi quyết định cùng notification khi có. End receipt, output, completion và memory đủ điều kiện trong finalization | Timer, Signal, Update do Temporal điều phối |

Trên path release có project-policy lock, luôn lấy trước run lock. E0 chụp thứ tự các lock còn lại từ SQL thật, kể cả model governance và budget. Dùng cùng connection/transaction cho scope và thao tác được bảo vệ. Không kéo network I/O vào lock. Sau lỗi commit không rõ kết quả, đọc lại identity trước khi quyết định. Không retry cả transaction bao quanh external send.


<a id="style"></a>

## 4. Quy ước code và kiểm thử kiến trúc

### 4.1 Mẫu cho pipeline

Mẫu trình bày C# theo quy ước đã chọn cho Control Plane. Các tên DTO, property, method signature và cách chuyển lỗi dưới đây chỉ minh họa. Trước khi sửa hãy đối chiếu `StepExecutionPipeline.cs`, `IStepPreparation`, `IStepCompletion` và Result thật. Nếu code hiện tại đã có cấu trúc này, giữ nguyên. Không tạo thêm bộ contract.

```csharp
internal sealed class StepExecutionPipeline(
    IStepPreparation preparation,
    IStepCompletion completion)
{
    /// <summary>
    /// Reuses a verified receipt before invoking the executor.
    /// </summary>
    public async Task<Result<StepResult>> ExecuteAsync(
        StepExecutionRequest request,
        Func<PreparedStep, CancellationToken, Task<Result<StepOutput>>> execute,
        CancellationToken cancellationToken)
    {
        var prepared = await preparation
            .PrepareAsync(request, cancellationToken);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        if (prepared.Value.CommittedResult is { } result)
        {
            return result;
        }

        var output = await execute(prepared.Value, cancellationToken);

        return await completion
            .CommitAsync(prepared.Value, output, cancellationToken);
    }
}
```

Điểm cần bảo vệ là business failure do delegate trả về vẫn tới completion nếu giao thức hiện tại cần ghi outcome. Không chèn `if (output.IsFailure) return output.Error` trước journal khi điều đó bỏ qua receipt. Không catch mọi exception để đổi thành Result. Lỗi SDK, cancellation và mất kết nối phải bảo toàn cơ chế phân loại hiện tại. Mẫu không thay thế cleanup, heartbeat và xử lý mất authority ở tầng activity.

### 4.2 Khi nào tách hoặc gộp class

| Vấn đề | Nên làm | Cần tránh |
|---|---|---|
| Nhiều branch tính quyết định từ một tập dữ liệu đã đọc | Tách hàm thuần, test bảng chân trị gồm trạng thái chưa xác định | Query DB lần hai trong helper và mở transaction mới |
| Một type vừa chọn route vừa gửi HTTP vừa commit receipt | Giữ gateway sở hữu protocol, adapter xử lý transport, store xử lý DB | Đẩy cả ba về worker hoặc mediator chung |
| Hai bước cùng kiểm quyền | Xác định timestamp, nguồn dữ liệu, authority và tác dụng của mỗi bước | Gộp check trước send với check trước release chỉ vì expression giống nhau |
| Helper chỉ được một nơi gọi và không sở hữu trạng thái | Private static cùng owner khi vẫn dễ đọc | Tạo interface, factory và DI registration mới |
| Method trên 60 dòng logic, class trên 200 dòng hoặc constructor trên 5 dependency | Cảnh báo review. Ghi quyết định tách theo trách nhiệm hoặc lý do giữ | Chia partial class cho qua ngưỡng hoặc gom dependency vào service locator |
| Nhiều file cùng thay đổi khi thêm task | Kiểm tra registry, DI và compiler nếu có thay đổi dạng plan | Mở rộng enum hoặc wire protocol chỉ để thêm fixture test |

### 4.3 Tái sử dụng style test Control Plane

E0 kiểm tra test F01–F14 đã triển khai thật hay mới có trong spec. E1 dùng lại checker chung khi có. Nếu cần chia sẻ, đặt trong test utilities độc lập, tránh project reference runtime → Control Plane. Bật cho file mới và member sửa trước. Ghi nhận nợ cũ riêng. Chỉ quét toàn cây khi baseline sạch hoặc có cơ chế phát hiện regression.

| Rule | Phạm vi và case âm/dương |
|---|---|
| F01–F02 | XML summary phải có dòng mở, mô tả và dòng đóng riêng. Comment tiếng Anh tối đa 100 cột kể cả indent. 100 qua, 101 lỗi |
| F03–F05 | Allman braces cho guard. Một dòng trống sau guard trước bước mới. Khai báo từ hai tham số thì mỗi tham số một dòng |
| F06–F08 | Tên file khớp type hoặc nhóm partial hợp lệ. Bốn space, LF, không whitespace cuối dòng. Một owner chính mỗi file. Không áp luật tên HTTP handler cho workflow/activity |
| F09–F11 | Không nhận nhầm URL hoặc raw string là comment. Mẫu chuẩn phải qua. Code thông thường tối đa 120 cột |
| F12–F13 | Độ dài và số dependency chỉ cảnh báo. Giữa member/type có một dòng trống, không tách attribute hoặc XML khỏi khai báo |
| F14 | Dùng semantic model phát hiện SQL ngoài owner. Cho phép SQL tham số hóa đúng lớp persistence đã duyệt. Không cấm SQL có điều kiện của fence/claim |

Cài kiểm tra bằng Roslyn cho trivia, syntax và symbol, NetArchTest.Rules hoặc kiểm tra project graph cho dependency. Mỗi lỗi báo đường dẫn, dòng và mã rule. Test checker bằng fixture đúng/sai, không quét fixture cố ý sai như source production. Không dùng regex đơn thuần cho XML hoặc SQL.

| Test kiến trúc | Điều kiện thất bại |
|---|---|
| `References_ExecutionPlane_RejectsControlPlaneDependencies` | Runtime hoặc worker tham chiếu host/feature Control Plane, migrator runtime hoặc vòng dependency mới |
| `Workflow_ExternalIo_RejectsForbiddenCalls` | Code workflow gọi trực tiếp clock thường, database, HTTP hoặc scheduling ngoài SDK. Giới hạn theo symbol workflow, không chặn adapter trong cùng assembly |
| `Provider_BypassedGateway_FailsArchitectureCheck` | MAF gọi provider trực tiếp, task connector bypass `IToolInvoker` hoặc executor tự ghi ledger |
| `Composition_DuplicateOrMissingKey_FailsValidation` | Key trùng, key thiếu fallback ngầm, scoped service bị giữ bởi singleton |
| `Contracts_PersistedWireNames_MatchBaseline` | Thay đổi workflow/activity/queue/signal/update hoặc serializer contract chưa có kế hoạch tương thích |
| `Runtime_StyleScan_FindsSourceFiles` | Scanner lọc hết source hoặc không chạy test nào nhưng CI báo xanh |

### 4.4 Quy tắc EF Core và SQL

- EF Core trực tiếp cho projection và thao tác thông thường đáp ứng đúng scope, concurrency và transaction. Với query dùng `AsNoTracking`, `Select` và phân trang ổn định khi cần.
- Duy trì SQL tham số hóa được review khi EF/provider không diễn đạt đúng atomic claim, lease, fencing, khóa theo thứ tự, conditional update hoặc accounting. Không thêm repository hoặc UoW bọc DbContext. Không bắt buộc một DbContext chung cho mọi activity.
- Mỗi SQL mới cần owner, yêu cầu EF còn thiếu, scope predicate, transaction, kỳ vọng số dòng, test tranh chấp và cách đo. Dùng tham số cho giá trị. Nếu mix EF và Npgsql phải dùng cùng connection và transaction thật.
- Không tạo migration trong worker. Đổi index hoặc schema cần kế hoạch bổ sung tương thích, kiểm tra nâng cấp DB có dữ liệu và rollback binary trước. Thay đổi namespace không phải lý do tạo migration.

<a id="tests"></a>

## 5. Thiết kế kiểm thử

### 5.1 Bốn tầng và cách tạo dữ liệu

1. **Unit và architecture.** Kiểm tra decision tables, mapper, error classification, registry, code format và dependency. Dùng fixed clock cho logic thuần. Giữ thời gian DB cho approval và lease. Không thay thời gian workflow bằng đồng hồ hệ điều hành.
2. **PostgreSQL integration.** Ưu tiên runner riêng sẵn có. Nếu chưa có Testcontainers, tích hợp fixture PostgreSQL vào runner thay vì dựng suite song song. Dùng image cùng major, extension, RLS, trigger, grants và migration artifact thật. Bootstrap bằng role riêng, exercise qua credential runtime non-owner. Seed hai org, một org có hai project. Đọc lại bằng scope mới.
3. **Temporal integration và replay.** Dùng service/namespace test riêng, đúng registration default và rollback, model mock và connector giả có khả năng giữ response. Replay history đại diện bằng `WorkflowReplayer` theo phiên bản SDK trong checkout. Replay history và chạy E2E thật kiểm hai rủi ro khác nhau.
4. **Recovery và tải.** Dùng worker process thật cho các crash window quan trọng. Test harness chỉ dừng process do fixture tạo, không dùng kill theo tên chung. Chạy workload kiểm soát trên DB/Temporal dành riêng cho test. Chỉ dùng dữ liệu tổng hợp.

Không giả định runner hiện tại đã dùng Testcontainers. Tránh khởi động hai PostgreSQL hoặc hai Temporal khi runner đã quản lý vòng đời. Giữ migration history và dữ liệu bất biến. Dùng Respawn với allowlist cho bảng reset an toàn. Với immutable trigger hoặc test nâng cấp, dùng DB riêng. Tách test song song qua DB/namespace hoặc serialize collection. Nếu Docker thiếu, báo BLOCKED cho integration và tiếp tục suite độc lập.

### 5.2 Ba kịch bản Codex phải hiện thực trước khi tối ưu

**A. Model/tool đã gửi rồi worker chết**

1. Chạy workflow với fake provider ghi số request theo action key hoặc call identity, lưu evidence độc lập với worker. Fake server xác nhận đã nhận đủ request rồi giữ response ở barrier có timeout.
2. Xác nhận DB đã commit permit trước khi provider nhận. Kết thúc process worker test sau khi fake server nhận và trước confirm. Khởi động replacement theo assignment. Cho Temporal retry hoặc kích hoạt recovery đúng giao thức hiện hữu.
3. Xác minh provider vẫn chỉ nhận một request cho identity này. Nếu chưa có confirm, receipt đang chặn resend, không có accepted output giả, liability chưa rõ vẫn được giữ. Test thêm lần ghi Unknown thất bại. Không tạo kết quả giả từ timeout.
4. Biến thể khác dùng barrier sau khi confirm đã commit, trước step commit. Retry được đọc receipt hợp lệ, không gửi lại. Đối chiếu usage, artifact ref và step receipt qua kết nối mới.

**B. Hai attempt tranh quyền commit**

1. A bind và prepare. Tạm dừng bằng hook chỉ trong fixture. Tạo takeover bằng cơ chế lease thật, sử dụng thời gian DB và cấu hình test hữu hạn. Không sửa fence trực tiếp để giả kết quả.
2. B nhận fence mới. Thử commit và cleanup A trước khi B release. A bị từ chối hoặc affected rows bằng 0 đúng contract. B còn quyền và chỉ B có thể hoàn tất.
3. Xác minh số receipt hợp lệ, cursor, attempt, activation, output và không có duplicate send. Chạy thêm trường hợp A commit trước khi lease thay đổi để kiểm nhánh replay. Không dùng sleep để ép thứ tự.

**C. Terminal projection gặp finalizer**

1. Tạo fixture đã có candidate hợp lệ. Dùng barrier trước khi finalizer lấy lock hoặc trước projection recheck. Không yêu cầu hai writer vượt qua cùng một lock đang giữ.
2. Trường hợp end commit thắng, projection đọc lại terminal và không ghi đè. Trường hợp DB còn active và Temporal đã Completed, projection hợp lệ đưa về đối soát theo baseline. Writer thua không được ghi accepted output hoặc memory trái quyền.
3. Chạy với memory có consent, consent đã thu hồi và stale revision. So sánh end receipt, accepted ref, status, revision và HTTP output thực tế. Chốt hành vi conflict bằng characterization test trước khi thay đổi.

Mỗi barrier cần timeout, cleanup trong finally và lỗi có chẩn đoán bằng ID đã lọc. Không mở endpoint debug hoặc fault switch cho production. Test hook trong host test phải có lifetime riêng và không làm thay đổi protocol.

### 5.3 Bộ lệnh xác minh

Bắt đầu từ các suite được onboarding dẫn tại `src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios/`. Lệnh dưới đây dựa trên onboarding, cần kiểm chứng ở E0. Xác nhận đường dẫn solution, runner, lock file, SDK và filter thực chạy test. Bổ sung lệnh riêng của architecture, style và replay nếu runner không bao phủ.

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln -c Release --no-restore

CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh \
  --filter FullyQualifiedName~StepLifecycleTests

CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh \
  --filter FullyQualifiedName~TaskWorkerCutoverTests

CONFIGURATION=Release bash src/ExecutionPlane/tests/run.sh

dotnet format WionAgent.sln --verify-no-changes --no-restore \
  --include src/ExecutionPlane
```

Với PR nhỏ, chỉ định file thay đổi cho format nếu cả cây đang có nợ cũ. Không chạy auto-format toàn solution. Bằng chứng mỗi lần chạy gồm SHA, runner, filter, số pass/fail/skip, version DB/Temporal và log đã ẩn dữ liệu. Filter 0 test, thiếu history hay suite bị skip không phải kết quả pass.

<a id="roadmap"></a>

## 6. Kế hoạch triển khai

| Phase | Mục tiêu | Scenario chính |
|---|---|---|
| [E0](#e0) · [Prompt](#prompt-e0) | Chụp hiện trạng, thiết lập baseline | Refund, wire contract, SQL và history |
| [E1](#e1) · [Prompt](#prompt-e1) | Đồng bộ code format và dependency | F01–F14, host DI, 2 topology |
| [E2](#e2) · [Prompt](#prompt-e2) | Đơn giản hóa step và authority | R04–R05 |
| [E3](#e3) · [Prompt](#prompt-e3) | Dispatch, binding và terminal projection | R01–R03, R13–R15 |
| [E4](#e4) · [Prompt](#prompt-e4) | Model gateway và FinOps | R06–R08 |
| [E5](#e5) · [Prompt](#prompt-e5) | Task, tool, function MAF | R07, R09–R10 |
| [E6](#e6) · [Prompt](#prompt-e6) | Graph, approval, memory và finalization | R11–R16 |
| [E7](#e7) · [Prompt](#prompt-e7) | Đo hiệu năng và kiểm soát quá tải | Saturation, fairness, pool contention |
| [E8](#e8) · [Prompt](#prompt-e8) | Replay, recovery và diễn tập phát hành | Toàn bộ R01–R16 và cutover |

Thứ tự trên tối ưu cho PR nhỏ và ít xung đột. Nếu E0 tái hiện lỗi P0, tách ngay regression test và bản sửa nhỏ cho lỗi đó trước cleanup. Mỗi phase chạy lại test chạm tới luồng cũ, kiểm tra build/style và ghi cách rollback. Không chạy nhiều coder cùng sửa shared Data, DI root, workflow hoặc cùng transaction owner.

<a id="e0"></a>

### E0 · Chốt baseline và phạm vi

**Đọc** — `onboarding.md`, `architecture.md`, `README.md`, AGENTS có hiệu lực, `tests/run.sh`, project graph, registrations, transaction SQL, worker config và CI. Kiểm tra cả đường dẫn entrypoint `ControlPlane/Modules/Deployment/Deployment.Features/Features/Runs/AdmitRun/`.

**Làm** — Tạo bảng `operation → callers → authority → owner commit → identity → replay rule → test`. Chụp danh mục wire, slot, queue, version, status, lock order, capability grants. Chạy refund với ba outcome. Lưu history tổng hợp từ binary baseline trước khi đổi code và trace các ID tương ứng. Ghi nhận SQL count, thời gian và wrapper trên một luồng.

**Test** — Chạy runner không filter, xác minh test có trong checkout. Dùng `TemporalNotificationTests` và `TaskWorkerCutoverTests` làm smoke. So sánh response 202 với trạng thái commit. Chạy runtime với Control host tắt sau admission.

**Gate và rollback** — Xuất baseline, test đã đỏ, phần chưa xác minh, scope ưu tiên và mapping test R01–R16. Không sửa nghiệp vụ. Hoàn tác riêng fixture và tài liệu nếu cần.

<a id="e1"></a>

### E1 · Code style, project graph và DI

**Làm** — Merge file hướng dẫn theo marker. Tái sử dụng checker hiện có. Áp dụng F01–F14 phiên bản Execution, thêm assertion dependency và DI ở mục 4.3. Chuẩn hóa slice nhỏ được chạm, không rename type public. Chỉ bỏ wrapper thuần có bằng chứng.

**Test** — Unit test checker với fixture đúng/sai. Khởi động default host và rollback host trên DB/Temporal test. Kiểm tra Task Worker có đúng hai poller mặc định, agent không poll task, registry không nhận key trùng, hai activity khác nhau không dùng chung scope.

**Gate và rollback** — Không reference mới sang Control Plane. Không đổi registration hoặc queue ngoài mục tiêu. Revert từng thay đổi DI độc lập với editorconfig.

<a id="e2"></a>

### E2 · StepExecutionPipeline và authority

**Đọc** — `Runtime.Temporal/Activities/ActivityScope.cs`, `RunActivityAuthorizer`, `Runtime.Core/Execution/StepExecutionPipeline.cs`, `DynamicStepPreparation`, `DynamicStepJournal`, `StepReleasePolicy` và `StepOutputVerifier`.

**Làm** — Lập bảng nhánh prepare fail, replay, execution success, business failure, cancellation và stale fence. Mỗi nhánh chỉ có một nơi quyết định tiến bước. Tách pure rule nếu cần. Giữ recheck khi commit và owner cleanup. Không ép join/map/approval/end đi qua pipeline này.

**Test** — Mở rộng `AuthorityAndReceiptTests`, `StepLifecycleTests` và `DeclarativePureTaskTests`. Bao phủ R04–R05, wrong queue, sai lineage, cross-project, graph cursor stale, rollback sau artifact insert, delegate count khi replay bằng 0, cancellation khác lỗi nghiệp vụ.

**Gate và rollback** — Một step hợp lệ tiến đúng một lần. Quyền bị thu hồi không release. Revert thay đổi code nội bộ, không xóa receipt để chạy lại.

<a id="e3"></a>

### E3 · Dispatcher, binding và projection

**Đọc** — `DurableDispatchService`, `PostgresOutbox`, `TemporalWorkflowEngine`, `RunActivityBindingStore`, `PostgresOutbox.Projection`, `PostgresRunStore`.

**Làm** — Giữ dispatcher là vòng điều phối claim → RPC → ACK/retry. Tách quyết định thuần về exact binding và terminal khi phát hiện lặp. Phân biệt delivery lease, activity lease và projection lease. Giữ điều kiện lệnh trước đã gửi, thời gian chờ retry, trạng thái dead và mapping. Không chuyển control của state sang Temporal.

**Test** — Mở rộng `TemporalNotificationTests`. Thêm `StartBindingTests` và `TerminalProjectionTests` nếu còn thiếu. Bao phủ R01–R03 và R13–R15. Cho dispatcher offline rồi bật lại, claim cạnh tranh, stale ACK, cancel/notify sau start chưa sent, duplicate start sai memo, dead command và projection lease cũ.

**Gate và rollback** — Chính xác một mapping hợp lệ, không skip predecessor, không có RPC trong transaction, output không bị tổng hợp. Rollback dispatcher theo cơ chế drain, tôn trọng lease đang hoạt động.

<a id="e4"></a>

### E4 · Model gateway và FinOps

**Đọc** — `Runtime.Models/Gateway/ModelGateway.cs`, `ModelDispatch.cs`, `ProviderRouter`, `PostgresModelCallStore`, `GatewayChatClient`.

**Làm** — Vẽ state machine từ enum và SQL thật. Chỉ tách quyết định replay, dispatch, pre-send abort và settlement khi khác trách nhiệm. Giữ kiểm tra quyền platform/org/project, credential và price pin. Capacity lease cục bộ được trả trên mọi nhánh. Giữ permit commit trước send, kiểm cuối và phân loại unknown.

**Test** — `BudgetAndFaultTests`, `AdvancedAgentTests` và ca A ở mục 5.2. R06–R08, duplicate call khác fingerprint, quota tranh chấp fan-out, claim cuối tháng UTC settle tháng kế tiếp, provider báo usage nhưng guardrail reject, lost settlement ACK và preflight deny.

**Gate và rollback** — Tối đa một send có thẩm quyền cho cùng identity trong scenario. Không double settle hoặc release khoản giữ chưa rõ. So sánh ledger và reserve qua scope mới. Rollback code, giữ hold để đối soát.

<a id="e5"></a>

### E5 · Task, tool gateway và MAF

**Đọc** — `TaskExecutorRegistry`, `BusinessActivityExecutor`, `GovernedToolTaskExecutor`, `MafAgentRuntime`, `MafFunctionMiddleware`, `ToolInvoker`, `ToolCallStore`, `MutationPolicy`.

**Làm** — Phân tách đường trả output thuần, output qua SDK và artifact xác nhận bởi tool. Kiểm tra function read-only qua đúng tool gateway. Slot 0 có thể trả kết quả trực tiếp hoặc intent. Slot 1 chỉ nhận evidence từ receipt đã confirm khi plan tương ứng. Không mở tool do model tự chọn ngoài pin.

**Test** — `HttpToolGatewayTests`, `AdvancedAgentTests`, `DeclarativePureTaskTests`. R07, R09–R10. Rotation/revoke trước send và trước confirm, sai input/edge, tool khác version, evidence thiếu, slot 1 replay, SDK descriptor sai. Thêm adapter test-only bằng extension hiện có và chứng minh không sửa dispatcher.

**Gate và rollback** — Không thêm send hoặc charge vì retry. MAF vẫn chỉ dùng function được pin. Không gộp model và tool protocols. Gỡ adapter test-only ngoài fixture, rollback registration riêng.

<a id="e6"></a>

### E6 · Graph, approval, memory và kết thúc run

**Đọc** — `DynamicWorkflow`, `ParallelActivation`, `ParallelJoin`, `ArtifactProjection`, `ApprovalWait`, `ApprovalNodeExecutor`, `DynamicRunFinalizer`, `ConversationMemory` và accepted output projection.

**Làm** — Giữ pinned order và chờ đủ member khi lỗi activity thông thường. Cancellation tiếp tục lan. Tách quyết định join nếu dễ kiểm thử hơn. Giữ deadline và quyết định theo DB. Không ghi memory từ candidate. Đối chiếu projection với E3.

**Test** — `ParallelRecoveryTests`, `TemporalNotificationTests` và ca C. R11–R16, fork entrypoint, member thiếu/sai/unknown, reject, timeout, signal sớm, duplicate Update, cancellation lúc chờ, CAS conflict, consent revoke. Replay history cũ sau từng thay đổi workflow.

**Gate và rollback** — Ba kết quả refund đều có accepted output đúng source khi hoàn tất hợp lệ. Workflow command order và timer tương thích. Nếu replay fail, quay lại binary tương thích trước khi xem xét version mới.

<a id="e7"></a>

### E7 · Hiệu năng và khả năng chịu tải

**Đọc** — `TaskPoolWorkerSlots`, `SharedTemporalWorkers`, host discovery, pool config, `PublishedCatalog`, graph batch reads và capacity leases.

**Làm** — Chạy ma trận mục 7. Chọn một bottleneck có chứng cứ. So sánh trước/sau cho một biến mỗi lần. Ưu tiên chỉnh mức concurrency hoặc query có số liệu trước khi tách host hay thêm cache.

**Test** — Task bão hòa trong khi workflow/control vẫn nhận approval và cancel. Hai project có tải lệch, cache nóng và lạnh, provider chậm, DB pool bị giới hạn, lease hết hạn. Chạy lại R04, R07, R12 và cutover sau khi chỉnh cấu hình.

**Gate và rollback** — Có dataset, số đo, ngân sách độ trễ và cấu hình cũ để quay lại. Nếu không thấy bottleneck, giữ code và xuất báo cáo. Không tăng throughput bằng cách bỏ check.

<a id="e8"></a>

### E8 · Diễn tập phát hành

**Làm** — Replay history trước refactor bằng candidate. Chạy full suite trên default và các ca cutover ở rollback topology. Kiểm chứng candidate với DB đã nâng cấp khi có migration, kiểm tra tính tương thích của binary trước. Gỡ adapter tạm khi đã hết caller.

**Test** — `TaskWorkerCutoverTests`, `ParallelRecoveryTests`, toàn ma trận R01–R16. Dừng worker giữa fan-out, approval, confirm và sau end commit. Đối chiếu trạng thái bằng công cụ chỉ đọc và API thật khi kiểm tra contract.

**Gate và rollback** — Hoàn thành mục 7–8. Ghi rõ test thiếu hoặc blocked. Chỉ diễn tập trong môi trường test. Release production cần quy trình vận hành và phê duyệt riêng.


## 7. Đo hiệu năng và vận hành

### 7.1 Kịch bản chuẩn và tiêu chí chấp nhận

Dùng cùng dataset tổng hợp, image, số replica, pool, namespace, provider delay, seed, cache state và profile tải cho hai revision. Tách warm-up khỏi phép đo. Bắt đầu với ít nhất ba lượt mỗi profile nếu môi trường cho phép, ghi số mẫu thực và khoảng dao động. Không diễn giải p99 từ vài chục request. SLO production phải lấy từ chủ hệ thống hoặc baseline đã được chấp nhận.

| Kịch bản | Đo riêng | Khi nào thay đổi |
|---|---|---|
| Pure task lặp với plan đã pin | SQL/step, thời gian giữ lock, allocations, p50/p95/p99, cache hit | Nếu cùng snapshot được parse lặp, tái sử dụng snapshot bất biến sau khi xác minh key |
| Fan-out tăng dần trong giới hạn plan | Throughput, batch query count, join latency, queue wait, reservation contention | Nếu truy vấn tăng theo số member ngoài dự kiến, kiểm tra batch và index bằng execution plan tại DB test |
| Task chậm, control bận | Schedule-to-start theo queue, DB connection wait, slot utilization, approval/cancel latency | Nếu control chờ do pool chung, giới hạn task đồng thời rồi đo lại. Chỉ thử tách pool nếu còn nghẽn và tổng kết nối an toàn |
| Org A tải cao, org B tải thấp | Thời gian chờ giữa các project, throughput mỗi nhóm, lease expiry, outbox oldest age | Nếu B bị bỏ đói, kiểm tra assignment và fairness trước khi tăng worker |
| Model, connector chậm và lỗi | Permit age, before-send abort, unknown, hold age, capacity wait, số request vật lý | Khi outcome không rõ tăng, đối chiếu timeout và preflight. Không tự thêm retry |
| Dispatcher restart | Thời gian phục hồi backlog, stale ACK, mismatch, projected run count | Chỉ đổi batch hoặc poll interval khi giữ được thứ tự và lease |

**Ngưỡng đề xuất cho benchmark test** — Lỗi sai scope, duplicate mutation, double settlement, stale commit thành công và replay không tương thích đều phải bằng 0 trong bộ kiểm thử. Với cùng workload, dùng mức tăng p95 control 10% so với baseline như ngưỡng mở điều tra ban đầu, không dùng con số này để công bố SLA. Nếu variance vượt ngưỡng, tăng số mẫu hoặc cô lập hạ tầng. Một benchmark nhanh hơn không bù được vi phạm correctness.

### 7.2 Dashboard và hướng xử lý

| Tín hiệu | Cách kiểm tra | Hành động an toàn đầu tiên |
|---|---|---|
| Outbox chậm hoặc dead tăng | Predecessor, tuổi claim, fence, exact Temporal execution | Kiểm tra dispatcher, assignment và kết nối. Không tự đánh dấu sent |
| Unknown call hoặc budget hold già | Call ID, slot, action key, permit, quote, ledger, bằng chứng provider | Chặn gửi lại. Tra cứu chỉ đọc, giao người có quyền đối soát |
| Rejection do stale lease tăng | Poller saturation, heartbeat, DB wait, attempt, credential rotation | Giảm tải và kiểm tra scope. Không tăng lease mù quáng |
| Temporal đóng nhưng DB active | Projection lease, exact engine status, end receipt, accepted ref | Kiểm tra projection. Không đổi DB sang completed chỉ để khớp Temporal |
| Approval bị trễ | Thời điểm commit quyết định, outbox send, notification, resolve và DB deadline | Tách thời gian chờ của người dùng khỏi thời gian chờ hệ thống |
| Step hoặc ledger lệch | So sánh identity, fingerprint, receipt, artifact và usage | Dừng rollout, giữ nguyên evidence đã lọc, không sửa trực tiếp dữ liệu |

Dùng dimensions hữu hạn như pool, queue family, operation, outcome, error category. Run ID, workflow ID, call ID, project ID và command ID chỉ dùng ở trace/log được phép. Không ghi prompt, memory, input/output JSON, secret, token, URL chứa credential hoặc toàn bộ exception từ provider chưa lọc. Dùng canary synthetic để kiểm log, trace và payload history.

### 7.3 Đối soát kết quả chưa rõ

1. Lấy scope và identity đã xác thực, xác định exact run, invocation, slot hoặc action, receipt và fence cuối. Kiểm tra trạng thái qua read model hoặc công cụ nội bộ được cấp quyền.
2. So sánh receipt nội bộ với chứng cứ provider bằng lookup chỉ đọc nếu có. Một timeout, thiếu log hoặc lease hết hạn không chứng minh provider chưa nhận.
3. Nếu đã confirm, dùng đường recovery chính thức có kiểm tra fingerprint và quyền. Nếu có bằng chứng chưa gửi, chỉ dùng đường abort được protocol hỗ trợ. Dữ liệu không đủ thì giữ trạng thái đối soát và khoản dự phòng liên quan.
4. Mọi quyết định thủ công phải có người chịu trách nhiệm, evidence đã lọc, actor, thời điểm, lý do, audit và kiểm tra idempotency. Nếu chưa có lệnh xử lý chuẩn, ghi gap ở E0 và giữ nguyên trạng thái. Không tự phát minh SQL sửa dữ liệu sản xuất.

<a id="release"></a>

## 8. Điều kiện phát hành và rollback

### Golden workflow — refund-parallel-approval

Chạy cùng definition và kiểm source ref thay vì chỉ kiểm mã HTTP. Đường chính là `lookup → fan-out → advisor + reviewer → merge → project-result → review-gate`. Cả ba end node lấy output từ `project-result`. Tên node không tự động là giá trị business outcome.

| Case | Kỳ vọng cần kiểm |
|---|---|
| Approve | Đi tới end `approved`, run hoàn tất hợp lệ, accepted ref đúng source và outcome theo fixture thực |
| Reject | End `rejected`, DB có thể `completed` với business outcome `rejected` |
| Timeout | End `expired`, DB có thể `completed` với business outcome `approval-timeout` |
| Cancel | Không trả accepted JSON nếu không có end commit hợp lệ. Phân loại theo trạng thái thực và nghĩa vụ chưa rõ |
| Recovery | Tắt Control API sau admission, khởi động lại worker giữa fork hoặc approval theo kịch bản. Dùng command fixture có thẩm quyền nếu cần quyết định. Kết quả không bị nhân đôi |

Workflow này không tự chứng minh đường mutation hoặc agent function hai slot. Bổ sung fixture chuyên biệt cho từng đường ở E4/E5. Dùng thêm ca có output bị guardrail từ chối sau khi usage đã settle.

### Trình tự diễn tập

1. **Trước cutover** — Chụp history tổng hợp cho run cũ đã đóng và run đang giữa fan-out, đang chờ duyệt hoặc có cancel. Kiểm tra version registry, assignment, token/role và số queue. Replay candidate. Phân biệt fixture history replay với execution thật.
2. **Tương thích dữ liệu** — Nếu có migration, apply artifact ngoài hai plane trên DB test có dữ liệu trước khi chạy worker mới. Kiểm chứng cả binary mới và cũ. Nếu binary cũ không đọc được schema hoặc history mới, chặn rollback trực tiếp và tách kế hoạch versioning.
3. **Canary** — Dùng project/shard test cô lập. Dừng nhận việc mới theo cơ chế có sẵn, drain poller cũ có giới hạn, giữ heartbeat khi cần. Tránh poller chạy lẫn version chưa chứng minh tương thích. Xác minh workflow, control, task và agent đều có consumer đúng quyền.
4. **Rollback topology** — Nếu onboarding vẫn đúng với source, dùng `Execution.Workflow.Worker` cho workflow/control và `WION_TASK_QUEUES=execution` cho Task Worker. Kiểm tra registration, assignment, role và số poller trước khi chuyển. Không thay queue family. Rollback topology khác với rollback binary.
5. **Dừng rollout** ngay khi có mismatch history, duplicate side effect, lệch ledger, output không có receipt, sai scope hoặc quyền stale. Giữ lại history, manifest, permit, ledger và DB đã commit. Khôi phục build tương thích đã xác nhận. Không xóa receipt hoặc replay side effect để làm sạch trạng thái.

### Checklist cuối cùng

- [ ] Bản đồ source, wire snapshot, dependency graph và quyền ghi đã đối chiếu với commit thực.
- [ ] Tất cả R01–R16 có test tương ứng và kết quả. Không có filter 0 test bị tính là pass.
- [ ] Có log của build, style, architecture, PostgreSQL, Temporal, history replay và cutover.
- [ ] Cả hai topology được kiểm tra theo phạm vi hỗ trợ. Execution chạy được khi API đã dừng.
- [ ] Ba nhánh refund, mutation có approval, agent function hai slot và ledger qua tháng đều được kiểm.
- [ ] Kiểm tra cách ly scope, revoke, consent, log và artifact không có rò rỉ.
- [ ] Có số liệu trước/sau, kết quả kiểm tra quá tải, cách phát hiện starvation và hành động rollback.
- [ ] Có người chịu trách nhiệm xử lý unknown/hold, dashboard, đường đối soát và diễn tập phục hồi.
- [ ] Những phần chưa xác minh được ghi rõ. Chỉ đánh giá sẵn sàng production theo bằng chứng thực tế và SLO đã chốt.

<a id="prompts"></a>

## 9. Prompt cho Codex theo từng phase

Mỗi prompt dùng trong một phiên riêng. Đường dẫn tương đối tính từ root. Nếu repo có đường dẫn khác, tìm bằng tên file. Mỗi báo cáo cần nêu baseline SHA, thay đổi thực tế, lệnh đã chạy, số pass/fail/skip, điều chưa xác minh và cách quay lui. Nếu phát hiện vi phạm correctness, giữ regression test và tách fix khỏi cleanup.


<a id="prompt-e0"></a>

### Prompt E0 · Baseline và kiểm kê

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E0 theo mục 6.
Đọc onboarding, architecture, host composition, run.sh, SQL và CI ở commit hiện tại.
So khớp những phần đã có với bản V2. Lập bảng operation, caller, quyền, owner, lock order,
wire identity, retry và test R01–R16. Chạy baseline build và runner thật, kiểm filter.
Thu history synthetic trước thay đổi cho refund, fan-out, approval và cancel. Ghi các test
đang đỏ và bottleneck chưa đo. Ghi trạng thái nếu thiếu môi trường. Không sửa business code.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e1"></a>

### Prompt E1 · Quy ước code và dependency

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E1 theo mục 6. Đọc báo cáo E0 và kiểm tra lại checkout.
Hợp nhất hướng dẫn Execution Plane theo marker, giữ rule cục bộ. Tái sử dụng checker
Control Plane nếu đã có. Áp dụng F01–F14 theo mục 4, thêm test âm và dương, project references,
DI scope, duplicate key, default host và rollback host trên hạ tầng test.
Chỉ inline wrapper thuần đã kiểm caller, reflection, lifetime và wire compatibility.
Không áp dụng quy ước HTTP handler cho activity. Không reformat ngoài phạm vi.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e2"></a>

### Prompt E2 · Authority và step lifecycle

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E2 theo mục 6. Đọc báo cáo E1 và kiểm tra lại checkout.
Trace ActivityScope → authorizer → pipeline → preparation → journal → release.
Bổ sung R04–R05 trước khi sửa. Dùng hai connection, takeover và bounded barriers.
Chốt số lần delegate chạy ở từng nhánh. Giữ receipt replay, cancellation, failure journaling,
live release check và thứ tự lock. Giảm logic trùng nếu có bằng cách tách quyết định thuần.
Chạy AuthorityAndReceiptTests, StepLifecycleTests, DeclarativePureTaskTests và suite liên quan.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e3"></a>

### Prompt E3 · Dispatch và đối soát terminal

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E3 theo mục 6. Đọc báo cáo E2 và kiểm tra lại checkout.
Mở rộng TemporalNotificationTests và các test binding/projection cho R01–R03, R13–R15.
Chạy tranh chấp ACK và first bind theo cả hai thứ tự, start trùng sai memo, crash sau RPC,
stale ACK và projection gặp finalizer. Kiểm tra đúng exact Temporal Run ID và ba loại fence.
Chỉ gộp logic so khớp thuần nếu đang lặp. Tách transaction claim khỏi RPC. Không đổi wire.
Xác minh predecessor, retry, dead, cancel và không tạo output giả.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e4"></a>

### Prompt E4 · Model gateway và FinOps

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E4 theo mục 6. Đọc báo cáo E3 và kiểm tra lại checkout.
Đối chiếu enum/SQL thực với vòng đời quote, capacity, permit, reserve, send và settle.
Viết R06–R08 bằng provider test có counter và barrier độc lập. Kiểm preflight deny,
crash sau send, lỗi ghi Unknown, mất ACK settlement, tháng UTC và guardrail reject.
Giữ slot, fingerprint, quyền live và khoản giữ chưa rõ. Không thêm retry provider.
Chạy BudgetAndFaultTests, AdvancedAgentTests và so sánh ledger bằng connection mới.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e5"></a>

### Prompt E5 · Task, tool và MAF

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E5 theo mục 6. Đọc báo cáo E4 và kiểm tra lại checkout.
Trace task thuần, SDK và connector qua TaskExecutorRegistry. Kiểm function read-only
slot 0/1, evidence đã confirm, policy và MutationPolicy cho đúng cạnh và input được duyệt.
Thực hiện R07, R09–R10. Test duplicate key, revoke, rotation, crash sau confirm trước step,
replay sai fingerprint và tool thiếu pin. Đếm request tại fake connector.
Đơn giản hóa mapping hoặc DI khi cùng semantics. Không gộp giao thức model và tool.
Chạy HttpToolGatewayTests, AdvancedAgentTests, DeclarativePureTaskTests.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e6"></a>

### Prompt E6 · Graph, approval và finalization

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E6 theo mục 6. Đọc báo cáo E5 và kiểm tra lại checkout.
Viết hoặc bổ sung R11–R16 bằng PostgreSQL và Temporal test. Giữ pinned order,
membership, precedence của unknown, cancellation và deadline theo DB.
Chạy ba outcome refund, signal sớm, update trùng, stale memory revision và revoke consent.
Kiểm tra accepted output và projection bằng connection mới. Tách quyết định thuần khi cần.
Chạy ParallelRecoveryTests, TemporalNotificationTests và history replay trước/sau đổi workflow.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e7"></a>

### Prompt E7 · Tải và hiệu năng

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E7 theo mục 6. Đọc báo cáo E6 và kiểm tra lại checkout.
Dùng ma trận mục 7. Đo trước và sau với cùng dữ liệu và cấu hình. Tách thời gian chờ
queue, SQL, connection pool, lock, provider và control khi task bão hòa.
Kiểm tra fairness giữa project và chi phí thực theo slot. Chỉ tối ưu một bottleneck đã đo.
Nếu không có bằng chứng, giữ code và ghi báo cáo. Không tăng concurrency một cách mù quáng.
Chạy R04, R07, R12 và cutover sau mỗi thay đổi cấu hình. Ghi cách phục hồi cấu hình cũ.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

<a id="prompt-e8"></a>

### Prompt E8 · Release rehearsal

```text
Đọc AGENTS.md có hiệu lực, src/ExecutionPlane/AGENTS.md và
docs/refactoring/WIONAGENT-EXECUTION-PLANE-REFACTOR-V2.md.
Chỉ thực hiện E8 theo mục 6. Đọc báo cáo E7 và kiểm tra lại checkout.
Đối chiếu toàn bộ R01–R16 và checklist mục 8. Chạy build, style, architecture, full runner,
replay history cũ, refund E2E, recovery khi API offline và TaskWorkerCutoverTests.
Diễn tập default topology sang rollback topology trong môi trường test. Xác minh binary cũ
đọc được dữ liệu và history tương ứng. Ghi rõ chiều tương thích chưa chứng minh.
Đưa quyết định release có điều kiện dựa trên bằng chứng. Không deploy production.
Báo file đã đổi, lệnh, số pass/fail/skip, blocker, invariant và rollback. Không tự chuyển phase.
```

## 10. Biểu mẫu evidence cho từng PR

```text
Phase, SHA gốc, SHA ứng viên và phạm vi
Nguồn đã đọc và khác biệt với onboarding
Đường gọi trước và sau, wrapper hoặc quyết định trùng đã loại
Owner transaction, lock order, scope, identity và invariant giữ lại
Bảng Rxx → tên test → kết quả → vị trí evidence đã lọc
Lệnh build, format, architecture, integration và replay
Số test pass / fail / skip, filter 0 test, phần chưa chạy
SQL count, latency, pool wait, provider request count và ledger khi liên quan
Khả năng tương thích dữ liệu, history, binary và topology
Rủi ro còn lại, cách quay lui, điều kiện chuyển phase
```

## 11. Nguồn đối chiếu

- `onboarding(1).md`, 315 dòng, bản người dùng cung cấp trong phiên này. Các số dòng ở mục 1 trỏ tới bản đó. Đây là mô tả hành vi, không phải source hoặc test report.
- `WIONAGENT-EXECUTION-PLANE-REFACTOR.md`, bản trước. Dùng để đối chiếu các invariant và nhận diện đầu việc đã được phản ánh trong onboarding mới.
- `WIONAGENT-CONTROL-PLANE-REFACTOR.md` và hướng dẫn `AGENTS.md` Control Plane. Dùng lại format, Result, ownership và cơ chế kiểm thử. Các rule SQL và naming trong tài liệu này được điều chỉnh theo đặc thù Execution Plane.
- [Temporal .NET SDK — kiểm thử và replay history](https://docs.temporal.io/develop/dotnet/best-practices/testing-suite)
- [Temporal .NET SDK — mã nguồn và ví dụ](https://github.com/temporalio/sdk-dotnet)
- [PostgreSQL — explicit locking và deadlock](https://www.postgresql.org/docs/current/explicit-locking.html)
- [Testcontainers for .NET — PostgreSQL](https://dotnet.testcontainers.org/modules/postgres/)
- [EF Core — transaction và dùng chung connection](https://learn.microsoft.com/en-us/ef/core/saving/transactions)

Các liên kết kỹ thuật phục vụ việc triển khai. Luôn kiểm tra phiên bản thư viện và cấu hình mà repository đang pin.
