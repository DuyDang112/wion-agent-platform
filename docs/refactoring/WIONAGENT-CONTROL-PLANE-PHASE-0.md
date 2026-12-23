# Control Plane P0 — baseline và bàn giao

Baseline là working tree ngày 22/12/2026 trên HEAD `e16549ced849e5c7fcef625b25d2c847445ae1c2`, có các thay đổi chưa commit từ trước ở cả hai plane. Ma trận mô tả checkout này. Module đích là kế hoạch chuyển đổi theo [đặc tả](WIONAGENT-CONTROL-PLANE-REFACTOR.md), còn owner hiện tại nằm ở cột handler/store. P0 chỉ chốt hướng dẫn, tài liệu và test. Business code, migration và cấu hình chạy host giữ nguyên.

## Project, composition và giao diện HTTP

| Project / đường dẫn | Baseline |
|---|---|
| [ControlPlane.Api](../../src/ControlPlane/ControlPlane.Api/WionAgent.ControlPlane.Api.csproj) | Host .NET 10 duy nhất. Tham chiếu trực tiếp Workflow.Planning, Workflow.Serialization, Business.OrderManagement, Persistence.PostgreSql và Runtime.Infrastructure. Nhúng YAML examples từ `definitions/workflows` và `definitions/agents`. |
| [ControlPlane.Bootstrap](../../src/ControlPlane/ControlPlane.Bootstrap/WionAgent.ControlPlane.Bootstrap.csproj) | Job triển khai, sau migrator. Dùng `DemoPublisher.SetupAsync` cho execution và `TenancyBootstrap.InitializeAsync` cho directory/membership/receipt trong giao dịch riêng. |
| [ControlPlane.Web](../../src/ControlPlane/ControlPlane.Web/README.md) | Angular console, browser smoke nằm tại `tests/control-smoke.mjs`. |
| [Control Plane xUnit](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/WionAgent.ControlPlane.IntegrationTests.csproj) | Các test HTTP hiện có dùng Compose và `Shared/AuthoringHarness.cs`. Fixture P0 thêm dependency test-only `Testcontainers.PostgreSql` 4.17.0, dùng project references build-only đến ba executable. |
| [Persistence.PostgreSql](../../src/Persistence/Persistence.PostgreSql/WionAgent.Persistence.PostgreSql.csproj) và [Database.Migrations](../../src/Persistence/Database.Migrations/WionAgent.Database.Migrations.csproj) | Shared Data và migration authority ngoài hai plane. Npgsql và provider EF 10.0.0, EF tools/history 10.0.16. API và worker chỉ kiểm tra tương thích lúc khởi động. |
| [Runtime.Infrastructure](../../src/ExecutionPlane/Runtime.Infrastructure/WionAgent.Runtime.Infrastructure.csproj) | Sở hữu admission, projection, approval, conversation, reconciliation, publication reader/writer và runtime authorization dùng lại trong API. Các worker không tham chiếu ControlPlane.Api. |
| [WionAgent.sln](../../WionAgent.sln) và [Directory.Packages.props](../../Directory.Packages.props) | SDK pin 10.0.100 với `latestFeature`, SDK thực chạy 10.0.405. xUnit 2.9.3, Swashbuckle 10.1.0, Microsoft.OpenApi 2.7.5. Các entry point kiểm thử nằm trong scripts của từng plane và `tests/run-cross-plane-regressions.sh`. Checkout không có `.github/workflows`. |

- [Program.cs](../../src/ControlPlane/ControlPlane.Api/Program.cs) compose store bằng `AddPostgreSqlExecutionStore(..., "operator")`, rồi `AddControlPlane`. [ControlPlaneRegistration.cs](../../src/ControlPlane/ControlPlane.Api/ControlPlaneRegistration.cs) đăng ký từng service và gọi `Map` thủ công. Singleton giữ hai pool tách biệt theo role, vault, crypto, connectors/client, cache snapshot, example/business catalog. Scoped giữ `ProjectScopeSelection`, identity đã bind, `ControlDatabase`, feature services và runtime stores/readers. Hosted service `ControlSchemaStartup` kiểm schema. Không có scanner cho endpoint/handler/validator, module project, FluentValidation hoặc write DbContext trong API hiện tại.
- Request API bị giới hạn 64 KiB, JSON strict với depth 32, trường dư và key trùng bị từ chối. Thứ tự là telemetry, xử lý exception/status, Swagger nếu bật, rate limit, authentication, middleware scope, authorization, sau đó endpoint. OpenAPI ID tài liệu `v1`, version mô tả `v2.1-preview`, scheme bearer. Endpoint không đặt `WithName` riêng.
- [Access.cs](../../src/ControlPlane/ControlPlane.Api/Security/Access.cs), [ProjectAccess.cs](../../src/ControlPlane/ControlPlane.Api/Security/ProjectAccess.cs) và [ServiceAccountAuthentication.cs](../../src/ControlPlane/ControlPlane.Api/Security/ServiceAccountAuthentication.cs) chọn bearer local/OIDC hoặc service-account. Human dùng subject xác minh và membership/custom role live. Service-account phải khớp project trong route, hash credential, active/expiry và custom grant, chỉ có read/edit/publish/operate. Org admin thỏa mọi policy project. Project admin thỏa bốn policy nghiệp vụ và project-admin. Reader/editor/publisher/operator đều đọc được. Ba quyền ghi tương ứng editor/publisher/operator, quyền custom được cộng theo scope. `platform-admin` là kiểm tra actor tường minh, `human` là filter loại service-account. Middleware trả 403 khi thiếu project membership hợp lệ, trước khi truy vấn resource. `MapProject` có filter active riêng, chỉ áp dụng nhóm đánh dấu ★ bên dưới.
- [Result.cs](../../src/BuildingBlocks/Domain/Primitives/Result.cs) dùng `Result<T>.IsSuccess/Error/Value`. [ApiResults.cs](../../src/ControlPlane/ControlPlane.Api/Infrastructure/Http/ApiResults.cs) tạo ProblemDetails với `title` và `code`. Forbidden 403, NotFound 404, Conflict/UnknownOutcome 409, Validation/BudgetExceeded 422, Unavailable 503. Thành công mặc định qua `From` là 204. Feature hiện thường trả `IResult` trực tiếp. `definition_rejected` có detail giới hạn 512 ký tự. [ApiExceptionHandler.cs](../../src/ControlPlane/ControlPlane.Api/Infrastructure/Http/ApiExceptionHandler.cs) ánh xạ thiếu execution authority 403, lỗi Npgsql transient và timeout 503. 401/403 do middleware hoặc 400 do JSON binding có thể mang ProblemDetails chuẩn thay vì mã nghiệp vụ.

## Schema và quyền sở hữu dữ liệu

- [ControlDatabase](../../src/ControlPlane/ControlPlane.Api/Infrastructure/Persistence/ControlDatabase.cs) mở connection đã bind bằng [ScopedPostgresConnection](../../src/Persistence/Persistence.PostgreSql/Tenancy/ScopedPostgresConnection.cs). Mỗi checkout gọi `set_config('wion.org', …, false)` và `set_config('wion.project', …, false)` theo session trên đúng connection, trước khi mở transaction nếu có. Npgsql reset khi close, cấm multiplexing và bỏ reset. Scoped DI bind một lần. `ControlReadDbContext` được tạo trong mỗi `ReadAsync`, với NoTracking và connection hiện hữu. `Scoped<T>()` lọc org/project thêm vào RLS. [ControlReadDbContext.cs](../../src/Persistence/Persistence.PostgreSql/Reads/ControlReadDbContext.cs) dùng keyless projection từ mapping chuẩn và chặn SaveChanges. API hiện ghi bằng Npgsql.
- Mapping vật lý trong [PlatformModel.cs](../../src/Persistence/Persistence.PostgreSql/PlatformModel.cs) và [Configurations](../../src/Persistence/Persistence.PostgreSql/Configurations). `control` giữ directory, membership, drafts, roles, service accounts, audit và bootstrap receipts. `execution` giữ project settings/authority, catalog/grants, definition keys/versions/deployments, connection/MCP/task versions, run state, approvals, activity leases, outbox, receipts, artifacts và FinOps. Owner ghi ở ma trận. `IdentityDatabase` có history riêng. ControlReadDbContext map 11 read rows, gồm drafts, published_versions, deployments, deployment_access, audit, runs, knowledge_access, agent_conversations, usage_ledger, budget_accounts, http_connections.
- [PlatformDbContext](../../src/Persistence/Database.Migrations/PlatformDbContext.cs), [design-time factory](../../src/Persistence/Database.Migrations/PlatformDesignTimeDbContextFactory.cs) và [snapshot](../../src/Persistence/Database.Migrations/Migrations/PlatformDbContextModelSnapshot.cs) ở migration project. History `public."__EFMigrationsHistory"` hiện chứa `20261221081947_InitialPlatformBaseline` và `20261222023523_ParallelActivations`. Migration thứ hai bổ sung `execution.parallel_activations`. `PlatformSchema` đòi đúng hai migrations ở host.
- [MigrationRunner](../../src/Persistence/Database.Migrations/MigrationRunner.cs) pin PostgreSQL major 17, kiểm tra target/role, giữ lock advisory transaction trong Repeatable Read, so EF model/history/schema contract, áp dụng SQL và ghi history trong cùng commit. Managed verify read-only. Legacy adoption chỉ qua `verify --expected legacy-001-008` và `adopt-baseline --expected legacy-001-008 --confirm` theo [runbook](../../deploy/postgres/README.md). Fixture dùng `migrate --database wion_control_p0` rồi `verify --database wion_control_p0 --expected managed` qua [MigrationProcess](../../src/Persistence/tests/MigrationProcess.cs).
- [SQL baseline](../../src/Persistence/Database.Migrations/Sql/Baseline) chứa functions, grants, RLS policies, reference data và triggers. Role `wion_control` và `wion_runtime` được provision bằng [local-roles.sql](../../deploy/postgres/provisioning/local-roles.sql). Trigger `seed_project_settings` chạy khi insert project. `OrganizationService` cập nhật defaults trên row đó trong cùng transaction. Trigger `monthly_usage` tổng hợp từ ledger theo tháng UTC. Trigger immutable bảo vệ audit, published versions, deployments, definition keys, HTTP/task versions, ledger và attestations. [ParallelActivations.txt](../../src/Persistence/Database.Migrations/Sql/Contracts/ParallelActivations.txt) là bộ fingerprint mang vào managed verify. Ví dụ fingerprint đã đối chiếu cho `columns` là `acfa692e70c63f2b8ead59926873c67232314bbde85f352defec388d804906f4`, cho `policies` là `9255948ea5ab8caa8d305e540dfbefa2e1d0be1cf4d36ca369d8c6a6386d6635`.

### SQL và transaction cần giữ khi chuyển

Danh mục này ghi SQL đã có. Thử nghiệm phương án EF và quyết định ngoại lệ cuối cùng thuộc phase chuyển từng slice. Ma trận chỉ ghi bảng/primitive chính. Mọi project endpoint còn đi qua truy vấn quyền và active filter nếu có.

| Vị trí và owner commit | SQL và ràng buộc cần giữ | Kiểm chứng hiện có hoặc cần bổ sung |
|---|---|---|
| `Security/ProjectAccess.cs`, `ServiceAccountAuthentication.cs`, `ControlPlaneRegistration.cs`, shared `Tenancy/ScopedPostgresConnection.cs` | Truy vấn quyền/live membership, `control.has_custom_membership`, kiểm active và bind session. SQL đều nhận parameter. | P0 foreign draft và Svc. Kiểm pool reuse/RLS riêng ở P1. |
| `Drafts/SaveDraft.cs`, `Infrastructure/Persistence/ControlDatabase.cs` | Create-only `ON CONFLICT DO NOTHING RETURNING`; update/archive CAS theo revision và archived flag. Audit cùng transaction. Archive dùng `PostgresTransactionRunner`. `AuthoringCompiler` đọc pinned agent draft bằng `FOR SHARE`. | Draft, P0. Route khác cùng bảng là task draft và publication marker. |
| `Authoring/PublishWorkflow.cs` → `Runtime.Infrastructure/Publication/Definitions/{DefinitionPublisher,PublishedDefinitionWriter}.cs` | `PublishWorkflow` commit, writer enlist connection và transaction của caller. Draft `FOR UPDATE` theo revision, project policy shared lock rồi model-version shared locks. Kiểm lại pins/grants trước ghi. Immutable business key và canonical JSON, deployment/access/knowledge, dấu draft và audit cùng commit. Preview chỉ đọc và dispose. | Author, Draft, P0, Pins. Thiếu fault injection giữa publication writes và cuộc đua revoke-before-commit có barrier. |
| `Deployments/RevokeDeployment.cs` | Conditional update trên row access và audit trong cùng transaction. Handler không lấy project-policy advisory lock. Immutable canonical deployment giữ nguyên. | Draft, Consent. |
| `Organizations/{DirectoryQueries,DirectorySql,OrganizationService}.cs`, `Memberships/MembershipService.cs`, `ProjectSettings/ProjectSettingsService.cs` | Directory SQL và SECURITY DEFINER list functions. `DirectorySql.LockAdminAsync` khóa org row `FOR UPDATE` rồi kiểm quyền live. Directory/project provisioning ghi org/project, budget, directory, entitlement mặc định và bootstrap profiles trong transaction. Project mới còn gọi `execution.assign_worker_templates`. Settings dùng project-policy lock và CAS. Sửa lifetime cap dùng conditional SQL giữ reserved/spent. | Directory, Tenant, Pg. Thiếu fault injection giữa directory và settings insert. |
| `Governance/{ProjectRoles,ServiceAccounts,MonthlyBudgets}.cs` | Directory admin lock trước CAS/role changes, rotation lưu token hash và revision. Monthly caps giữ reserved/spent. Budget write theo org trước project khi chạm cả hai. `control.monthly_project_costs` là projection. Ledger/usage không thuộc API cap writer. | Svc, Budget, Pg. Thiếu test rollback gây lỗi audit. |
| `ModelCatalog/{PlatformModelCatalog,ModelEntitlements,OrganizationProviderService,ProjectModelSnapshot}.cs` → `Runtime.Infrastructure/Publication/ModelRegistry.cs`, `Authorization/Credentials/OrganizationProviderCredentials.cs` | Catalog/entitlement mutation dùng exclusive model-version lock; project grant lấy project-policy trước model. Credential dùng vault riêng, CAS/audit, trạng thái revoke live. Model/price bytes bất biến. | Model, Provider, Pins. |
| `Connections/ConnectionCommands.cs`, `TaskRegistry/{TaskRegistryCommands,TaskRegistryQueries}.cs` → `Runtime.Infrastructure/Publication/Tasks/DeclarativeTaskStore.cs`, `ToolCalls/Connectors` | Directory admin lock khi admin command, sau đó project-policy exclusive cho state/version/grant. Validation dùng shared lock. Connection/operation/task immutable và exact pins, task publish khóa draft revision. Credential mã hóa trong vault, giữ receipt send-once khi runtime thực thi. Connection import/YAML thuần. | Task, Http. Thiếu characterization lẻ cho connection list/import/state/credential. |
| `McpRegistry/{McpRegistryService,McpRegistryQueries,McpDiscovery,McpOAuthService}.cs` → `Runtime.Infrastructure/ToolCalls/Connectors/Mcp/McpRefreshStore.cs` | Registry command admin lock rồi project-policy advisory lock. Discovery đọc/kiểm admin trước RPC, sync quay lại transaction registry để ghi. OAuth complete consume state trước token RPC, sau đó CAS refresh credential riêng. Raw SQL giữ scope, version và audit. | Mcp. Thiếu coverage Control-only cho OAuth begin/complete và schema drift sync. |
| `Runtime.Infrastructure/Admission/PostgresRunStore*.cs`, `Execution/Approvals/ApprovalCommandStore.cs`, `Outbox/PostgresOutbox*.cs` | Project-policy trước run lock. Admission ghi run, encrypted input và start outbox `sequence_no=0` trong một transaction, stable run ID/fingerprint. Cancel và approval sở hữu transaction và outbox tương ứng. Dispatch/Temporal ở worker sau commit, command ID giữ idempotency. | Outbox, Run, Worker. |
| `Runtime.Infrastructure/{Execution/Agents/ConversationStore,FinOps/ReconciliationStore,ToolCalls/ToolReconciliationStore}.cs` | Consent/revoke không ghi accepted conversation history. Reconcile giữ fencing, evidence, ledger UTC month và pending hold. Tool settlement attest-only, không resend. | Consent, Recon, ToolRecon, Budget. |
| `Runtime.Infrastructure/{Execution/Operations/ProjectOperationsReader,Execution/StepProjectionReader,ToolCalls/ToolCallProjectionReader}.cs` | Projection SQL đọc durable outbox/state, activation attempt zero và receipt/reconciliation. Scope và ordering là contract. | Outbox, Run, Worker, ToolRecon. |

Điểm cần chốt khi migrate từng slice. Nhánh publish workflow kiểm quyền actor tại middleware/filter, trong transaction khóa project policy, model và draft pins. Source chưa cho thấy recheck membership/publish permission của actor trong chính transaction `PublishWorkflow`. Đừng mô tả đó là bảo đảm baseline. Project policy và live model grants khác với quyền publish của request. `McpOAuthService` chia state consume và credential write qua hai commit vì có RPC giữa chúng. `DefinitionPublisher.PublishAsync` còn entry point tự mở transaction cho caller khác, API đi qua `PublishPreparedAsync` dùng transaction truyền vào. Bootstrap dùng `DemoPublisher` và tenant bootstrap riêng. Đây là các đường ghi cần giữ trong caller graph, tránh thay writer ở một đường rồi bỏ sót các caller còn lại.

## Ma trận chuyển endpoint

`V` = `/v1`, `O` = `/v1/organizations/{org:guid}`, `P` = `O/projects/{project:guid}`. Suffix có slash theo source. ★ khai báo thêm alias cùng verb và suffix dưới `V` khi bật `WION_LEGACY_PROJECT_ROUTES` với local/dedicated. Các hàng `P` khác chỉ có route scoped. `c.` là `control.`, `e.` là `execution.`. **R/W** là bảng chính đọc/ghi, `—` là không có giao dịch ghi. Tên class đăng ký trong heading nằm dưới `src/ControlPlane/ControlPlane.Api/Features/<thư mục>/<Tên>.cs`.

Rollback theo từng hàng dùng mã sau. **A** remap duy nhất verb+route về `Map`/handler trong heading, giữ policy, metadata và alias tương ứng. **D** quay về thêm SQL owner draft/task writer với CAS/audit, giữ revision đã commit. **G** quay về thêm SQL owner nguồn directory/grant/budget trong hàng, giữ audit, revoke và balance đã commit. **S** quay về thêm adapter tài nguyên/vault trong hàng, giữ bytes, pins, phiên bản và credential. **P** quay về thêm compiler/publisher hiện hành, giữ manifests và deployment/access state đã commit. **E** quay về adapter HTTP cũ và tiếp tục gọi chính store runtime trong hàng, giữ outbox, histories, fences và receipts. **H** quay về middleware/composition hiện tại. Tất cả rollback là đổi code/binary tương thích, không down migration và không replay side effect. Các mã coverage trỏ tới suite bên dưới, “gap” là chưa tìm thấy assertion riêng cho verb/suffix đó.

### Drafts/DraftEndpoints và Authoring/AuthoringEndpoints ★

| Verb + route | Owner hiện tại → module/slice | Policy | R/W và runtime contract | Test | Rollback |
|---|---|---|---|---|---|
| GET P/drafts/ | DraftQueries → Definitions/ListDrafts | read | R c.drafts, bounded kind filter/order, summaries | Draft | A |
| GET P/drafts/{id:guid} | DraftQueries → Definitions/GetDraft | read | R c.drafts, `draft+definition` và scoped 404 | P0, Draft | A |
| PUT P/drafts/workflows | SaveDraft.WorkflowAsync → Definitions/SaveWorkflowDraft | edit | W c.drafts/audit, create 201 hoặc CAS 200/409 | Draft | D |
| PUT P/drafts/agents | SaveDraft.AgentAsync → Definitions/SaveAgentDraft | edit | R model policy, W c.drafts/audit, revision pin | P0, Draft, Pins | D |
| DELETE P/drafts/{id:guid} | SaveDraft.ArchiveAsync → Definitions/ArchiveDraft | edit | W c.drafts/audit, soft archive CAS 204/409 | Draft | D |
| POST P/drafts/{id:guid}/validate | PublishWorkflow.FromDraftAsync → Deployment/ValidateDraft | edit | R c.drafts/pins, khóa revision, preview 200/409/422 | Draft | A |
| POST P/drafts/{id:guid}/publish | PublishWorkflow.FromDraftAsync → Deployment/PublishDraft | publish | W c.drafts/audit + e.definition_keys/published_versions/deployments/deployment_access/knowledge_access, retry cùng revision trả cùng deployment | Draft | P |
| POST P/workflows/validate | PublishWorkflow.ExecuteAsync → Deployment/ValidateWorkflow | edit | R c.drafts, e.project_settings/pins/grants, compiler preview | P0, Author, Draft | A |
| POST P/workflows/publish | PublishWorkflow.ExecuteAsync → Deployment/PublishWorkflow | publish | W publication tables và c.audit, trả deploymentId, republish cùng ID với audit mới | P0, Author, Pins | P |
| POST P/workflows/import-yaml | endpoint + YamlDefinitionReader → Definitions/ImportWorkflowYaml | edit | —, strict import bundle, không ghi version | Draft | A |

### Catalog/CatalogEndpoints, Deployments/DeploymentEndpoints và Audit/AuditEndpoints ★

| Verb + route | Owner hiện tại → module/slice | Policy | R/W và runtime contract | Test | Rollback |
|---|---|---|---|---|---|
| GET P/catalog/capabilities | BusinessCatalog → Definitions/ListBusinessCapabilities | read | —, SDK capability descriptors | gap | A |
| GET P/catalog/workflows | BusinessCatalog → Definitions/ListBusinessWorkflows | read | —, SDK workflow descriptors | gap | A |
| GET P/catalog/examples | ExampleCatalog → Definitions/ListExamples | read | —, tên YAML nhúng | Draft | A |
| GET P/catalog/examples/{name} | ExampleCatalog → Definitions/GetExample | read | —, AuthoringRequest từ resource | P0, Author, Draft | A |
| GET P/catalog/versions | endpoint + ControlReadDbContext → Deployment/ListPublishedVersions | read | R e.published_versions, bounded theo kind | Draft liên quan, gap list contract | A |
| GET P/catalog/versions/{id:guid} | endpoint + ControlReadDbContext → Deployment/GetPublishedVersion | read | R e.published_versions, canonical version scoped | gap | A |
| GET P/deployments/ | endpoint + ControlReadDbContext → Deployment/ListDeployments | read | R e.deployments/deployment_access, ẩn bootstrap profiles | gap | A |
| GET P/deployments/{id:guid} | endpoint + ControlReadDbContext → Deployment/GetDeployment | read | R e.deployments/deployment_access, digest và canonical manifest | P0, Author, Draft | A |
| GET P/deployments/{id:guid}/knowledge | endpoint + ControlReadDbContext → Resources/ListDeploymentKnowledge | read | R e.knowledge_access, exact version/digest | Consent | A |
| POST P/deployments/{id:guid}/revoke | RevokeDeployment → Deployment/RevokeDeployment | publish | W e.deployment_access/c.audit, runtime live access | Draft | P |
| POST P/deployments/{id:guid}/knowledge/{document:guid}/revoke | RevokeDeployment → Governance/RevokeKnowledgeAccess | publish | W e.knowledge_access/c.audit, immutable manifest | Consent | G |
| GET P/audit | endpoint + ControlReadDbContext → Governance/ListProjectAudit | read | R c.audit, bounded scoped immutable events | Draft, Model, Svc | A |

### Runs/RunEndpoints, Approvals/ApprovalEndpoints, Conversations/ConversationEndpoints, Reconciliation/ReconciliationEndpoints và FinOps/FinOpsEndpoints ★

| Verb + route | Owner hiện tại → module/slice | Policy | R/W và runtime contract | Test | Rollback |
|---|---|---|---|---|---|
| POST P/runs/ | PostgresRunStore.AdmitDynamicAsync → Deployment/AdmitRun | operate | W e.runs/artifacts/outbox + optional run_conversations/parallel_activations, 202 và stable admission fingerprint | Outbox, Run, Tenant | E |
| GET P/runs/ | endpoint + ControlReadDbContext → Deployment/ListRuns | read | R e.runs, bounded DTO projection | gap list contract | A |
| GET P/runs/{id:guid} | PostgresRunStore.InspectAsync → Deployment/GetRun | read | R e.runs/model_calls, scoped run projection | Outbox, Run | E |
| GET P/runs/{id:guid}/output | PostgresRunStore.ReadAcceptedAsync → Deployment/GetRunOutput | operate | R e.runs/artifacts, accepted result only 200/404/409 | Run | E |
| POST P/runs/{id:guid}/cancel | PostgresRunStore.CancelAsync → Deployment/CancelRun | operate | W e.runs/outbox, durable commandId, 204 | Outbox, Run | E |
| GET P/runs/{id:guid}/steps | StepProjectionReader → Deployment/ListSteps | read | R e.runs/step_executions/parallel_activations, attempt zero | Run, Worker | E |
| GET P/runs/{id:guid}/tools | ToolCallProjectionReader → Deployment/ListRunTools | read | R e.runs/tool_calls/tool_reconciliation, receipt projection | ToolRecon, Http | E |
| GET P/runs/{id:guid}/approvals/ | ApprovalCommandStore + PostgresRunStore → Deployment/ListRunApprovals | read | R e.runs/approval_requests, authority and deadline | Run | E |
| POST P/runs/{id:guid}/approvals/{node}/decision | ApprovalCommandStore → Deployment/DecideApproval | operate | W e.approval_requests/outbox, exact node/command id, Signal/Update after commit | Run, Http | E |
| POST P/conversations/ | ConversationStore.OpenAsync → Deployment/OpenConversation | operate | W e.agent_conversations, consent flag + deployment scope | Consent | E |
| GET P/conversations/{id:guid} | endpoint + ControlReadDbContext → Deployment/GetConversationConsent | operate | R e.agent_conversations, metadata | Consent | A |
| POST P/conversations/{id:guid}/revoke | ConversationStore.RevokeAsync → Deployment/RevokeConversationConsent | operate | W e.agent_conversations, deny future recall | Consent | E |
| GET P/reconciliation/models | ReconciliationStore.PendingAsync → Deployment/ListPendingModels | operate | R e.model_calls, pending unknown outcome | Recon | E |
| GET P/reconciliation/tools | ToolCallProjectionReader → Deployment/ListReconciliationTools | operate | R e.tool_calls/tool_reconciliation | ToolRecon | E |
| POST P/reconciliation/runs/{run:guid}/models/{call:guid} | ReconciliationStore.SettleAsync → Deployment/SettleModelCall | operate | W e.model_calls/runs/budget_accounts/usage_ledger, reconcile original UTC month | Recon | E |
| POST P/reconciliation/runs/{run:guid}/tools/{node} | ToolReconciliationStore.RecordAsync → Deployment/AttestToolOutcome | operate | W e.tool_reconciliation, evidence CAS/no resend | ToolRecon | E |
| GET P/finops/budget | endpoint + ControlReadDbContext → Governance/GetProjectBudget | read | R e.budget_accounts | Directory, Budget | A |
| GET P/finops/runs/{run:guid}/ledger | endpoint + ControlReadDbContext → Governance/ListRunLedger | read | R e.usage_ledger, stable bounded projection | Run, Budget | A |

### Organizations/OrganizationEndpoints, ProjectSettings/ProjectSettingsEndpoints và ConsoleAccess/ConsoleAccessEndpoints

| Verb + route | Owner hiện tại → module/slice | Policy | R/W và runtime contract | Test | Rollback |
|---|---|---|---|---|---|
| POST V/organizations/ | OrganizationService.CreateOrgAsync → Governance/CreateOrganization | platform-admin check | W c.organizations/org_members/audit + e.budget_accounts/organization_model_access, 201 | Directory, Tenant | G |
| GET V/organizations/ | DirectoryQueries.ListAsync → Governance/ListOrganizations | authenticated, visibility by subject | R `c.list_organizations`, bounded | Directory, Browser | A |
| GET O | DirectoryQueries.ReadAsync → Governance/GetOrganization | authenticated + visible | R c.organizations, organization_access_denied/404 | Directory liên quan, gap detail | A |
| PUT O | OrganizationService.RenameAsync → Governance/RenameOrganization | org-admin | W c.organizations/audit, admin recheck | Browser liên quan, gap rename | G |
| GET O/projects | DirectoryQueries.ListAsync → Governance/ListProjects | authenticated, visibility by subject | R c.project_directory/membership, bounded | Directory, Browser | A |
| POST O/projects | OrganizationService.CreateProjectAsync → Governance/CreateProject | org-admin | W e.projects/project_settings via trigger, budget_accounts, worker assignment, profiles, default grant, c.project_directory/audit, one transaction | Directory, Tenant, P0 | G |
| GET O/members | MembershipService.ListAsync → Governance/ListOrgMembers | org-admin | R c.org_members, bounded | Directory | A |
| PUT O/members | MembershipService.SetAsync → Governance/SetOrgMember | org-admin | W c.org_members/audit, last-admin guard | Directory | G |
| GET O/audit | DirectoryQueries.AuditAsync → Governance/ListOrgAudit | org-admin | R c.audit, scope org | Model | A |
| GET O/budget/monthly/projects | MonthlyBudgets.ListProjectCostsAsync → Governance/ListMonthlyProjectCosts | org-admin | R c.monthly_project_costs, UTC month | Budget | A |
| GET O/budget/monthly | MonthlyBudgets.ReadAsync → Governance/GetOrgMonthlyBudget | org-admin | R e.monthly_budgets, UTC month | Budget | A |
| PUT O/budget/monthly | MonthlyBudgets.SetAsync → Governance/SetOrgMonthlyBudget | org-admin | W e.monthly_budgets/c.audit, CAS, no reduce below occupied | Budget | G |
| GET O/budget | ProjectSettingsService.GetBudgetAsync → Governance/GetOrgBudget | org-admin | R e.budget_accounts, org cap + balances | Tenant liên quan, gap GET | A |
| PUT O/budget | ProjectSettingsService.SetBudgetAsync → Governance/SetOrgBudget | org-admin | W e.budget_accounts/c.audit, CAS và balances | Tenant, Directory | G |
| GET P/ | DirectoryQueries.ReadAsync → Governance/GetProject | read | R c.project_directory, scoped 404 | Browser liên quan | A |
| PUT P/ | OrganizationService.RenameAsync → Governance/RenameProject | project-admin | W c.project_directory/audit, admin recheck | gap | G |
| GET P/settings | ProjectSettingsService.GetAsync → Governance/GetProjectSettings | read | R e.project_settings, revision/allowlist | Directory, Model | A |
| PUT P/settings | ProjectSettingsService.SetAsync → Governance/SetProjectSettings | project-admin | W e.project_settings/c.audit, CAS/project gate | Directory, Model | G |
| GET P/models | ProjectSettingsService.ModelsAsync → Resources/ListEffectiveModels | read | R e.platform_model_catalog/organization_model_access/project_model_access/project_settings, flags được áp dụng vào projection | Model | A |
| PUT P/finops/budget | ProjectSettingsService.SetBudgetAsync → Governance/SetProjectBudget | project-admin | W e.budget_accounts/c.audit, CAS giữ spent/reserved | Directory, Tenant | G |
| GET P/members | MembershipService.ListAsync → Governance/ListProjectMembers | project-admin | R c.project_members/project_directory | Directory | A |
| PUT P/members | MembershipService.SetAsync → Governance/SetProjectMember | project-admin | W c.project_members/audit, no sibling admin | Directory, Tenant | G |
| GET V/access | endpoint → Governance/GetViewerAccess | authenticated + human | —, subject/name/platform role, no-store | Browser | A |
| GET O/access | endpoint + DirectoryQueries → Governance/GetOrgAccess | human + visible | R c.organizations, org-admin projection, no-store | Browser | A |
| GET P/access | endpoint + DirectoryQueries → Governance/GetProjectAccess | human + scoped membership | R c.project_directory, live policy flags, no-store | Browser | A |

### Governance/GovernanceEndpoints và ModelCatalog/ModelCatalogEndpoints

| Verb + route | Owner hiện tại → module/slice | Policy | R/W và runtime contract | Test | Rollback |
|---|---|---|---|---|---|
| GET P/operations | ProjectOperationsReader → Deployment/GetOperations | operate | R e.outbox/model_calls/runs, operational snapshot | Outbox, Browser | E |
| GET P/governance/roles | ProjectRoles → Governance/ListRoles | project-admin | R c.project_roles, bounded | Svc, gap list shape | A |
| PUT P/governance/roles/{id:guid} | ProjectRoles → Governance/SetRole | project-admin | W c.project_roles/audit, grant whitelist/CAS | Svc | G |
| GET P/governance/role-bindings | ProjectRoles → Governance/ListRoleBindings | project-admin | R c.role_bindings, bounded | Svc | A |
| PUT P/governance/role-bindings | ProjectRoles → Governance/SetRoleBinding | project-admin | W c.role_bindings/audit, live role | Svc | G |
| GET P/governance/service-accounts | ServiceAccounts → Governance/ListServiceAccounts | project-admin | R c.service_accounts, metadata only | Svc | A |
| POST P/governance/service-accounts | ServiceAccounts → Governance/CreateServiceAccount | project-admin | W c.service_accounts/audit, token returned once, hash stored | Svc | G |
| POST P/governance/service-accounts/{id:guid}/rotate | ServiceAccounts → Governance/RotateServiceAccount | project-admin | W c.service_accounts/audit, CAS new hash | Svc | G |
| POST P/governance/service-accounts/{id:guid}/revoke | ServiceAccounts → Governance/RevokeServiceAccount | project-admin | W c.service_accounts/audit, CAS live deny | Svc | G |
| GET P/governance/credentials/openai | endpoint → Resources/LegacyCredentialRead | project-admin | —, 410 `organization_credentials_required` | Provider liên quan, gap GET 410 | A |
| PUT P/governance/credentials/openai | endpoint → Resources/LegacyCredentialWrite | project-admin | —, 410 `organization_credentials_required` | Provider | A |
| GET P/finops/monthly/ | MonthlyBudgets.ReadAsync → Governance/GetProjectMonthlyBudget | read | R e.monthly_budgets, UTC month | Budget | A |
| PUT P/finops/monthly/ | MonthlyBudgets.SetAsync → Governance/SetProjectMonthlyBudget | project-admin | W e.monthly_budgets/c.audit, CAS và balances | Budget | G |
| GET V/platform/model-versions/ | PlatformModelCatalog → Resources/ListPlatformModels | platform-admin filter | R e.platform_model_catalog, price/version immutable | Model | A |
| GET V/platform/model-versions/audit | PlatformModelCatalog → Governance/ListPlatformModelAudit | platform-admin filter | R c.platform_model_audit | Model | A |
| POST V/platform/model-versions/ | PlatformModelCatalog.RegisterAsync → Resources/RegisterModelVersion | platform-admin filter | W e.platform_model_catalog/c.platform_model_audit, content-addressed price & exclusive model lock | Model, Pins | S |
| PUT V/platform/model-versions/{id:guid} | PlatformModelCatalog.EnableAsync → Governance/SetPlatformModelEnabled | platform-admin filter | W e.platform_model_catalog/c.platform_model_audit, live CAS under model lock | Model, Pins | G |
| GET O/model-providers/ | OrganizationProviderService.ListAsync → Resources/ListProviderCredentialMetadata | org-admin | R e.organization_model_providers/provider_credentials, redacted | Provider | A |
| PUT O/model-providers/{provider} | OrganizationProviderService.SetAsync → Resources/SetProviderCredential | org-admin | W e.organization_model_providers/provider_credentials/c.audit, encrypted secret + CAS/config | Provider | S |
| GET O/model-entitlements/ | ModelEntitlements.ListAsync → Governance/ListOrgModelEntitlements | org-admin | R e.organization_model_access/platform_model_catalog | Model | A |
| PUT O/model-entitlements/{id:guid} | ModelEntitlements.SetAsync → Governance/SetOrgModelEntitlement | org-admin | W e.organization_model_access/c.audit, exclusive model lock, parent enable | Model, Pins | G |
| GET P/model-entitlements | ModelEntitlements.ListAsync → Governance/ListProjectModelEntitlements | read | R e.project_model_access/platform_model_catalog | Model | A |
| PUT P/model-entitlements/{id:guid} | ModelEntitlements.SetAsync → Governance/SetProjectModelEntitlement | project-admin | W e.project_model_access/c.audit, project lock then model lock, parent enable | Model, Pins | G |
| GET P/model-versions | ModelEntitlements.ListAsync → Governance/ListProjectModelVersionsCompatibility | read | R e.project_model_access/platform_model_catalog, alias read-only | Model liên quan, gap alias parity | A |

### Connections/ConnectionEndpoints, TaskRegistry/TaskRegistryEndpoints và McpRegistry/McpRegistryEndpoints

| Verb + route | Owner hiện tại → module/slice | Policy | R/W và runtime contract | Test | Rollback |
|---|---|---|---|---|---|
| GET P/connections | endpoint + ControlReadDbContext → Resources/ListHttpConnections | read | R e.http_connections, max 100, credential present flag | Task liên quan, gap list shape | A |
| POST P/connections | ConnectionCommands.PublishConnectionAsync → Resources/PublishHttpConnection | project-admin | W e.http_connections/http_connection_versions/c.audit, exact version | Task, Http | S |
| POST P/connections/import-yaml | endpoint + YamlDefinitionReader → Resources/ImportHttpConnectionYaml | project-admin | —, strict DTO import | gap | A |
| POST P/connections/{id:guid}/operations/publish | ConnectionCommands.PublishOperationAsync → Resources/PublishHttpOperation | project-admin | W e.http_operation_versions/c.audit, pinned connection + operation version | Task, Http | S |
| PUT P/connections/{id:guid}/state | ConnectionCommands.ChangeStateAsync → Governance/SetHttpConnectionState | project-admin | W e.http_connections/c.audit, project gate + CAS, revoke live | Task liên quan, gap state case | S |
| PUT P/connections/{id:guid}/credential | ConnectionCommands.RotateCredentialAsync → Resources/RotateHttpCredential | project-admin | W e.http_connections/c.audit, encrypted credential + CAS | gap | S |
| GET P/tasks | TaskRegistryQueries → Definitions/ListTaskVersions | read | R e.task_versions/definition_keys/task_permissions, bounded | Task | A |
| GET P/tasks/{id:guid}/versions | TaskRegistryQueries → Definitions/ListVersionsForTask | read | R e.task_versions/definition_keys/task_permissions, curated MCP included | Task liên quan, gap detail list | A |
| POST P/tasks/validate | TaskRegistryCommands.ValidateAsync → Deployment/ValidateTask | edit | R e.http_connection_versions/http_operation_versions/task refs, no publication | Task | A |
| POST P/tasks/import-yaml | endpoint + YamlDefinitionReader → Definitions/ImportTaskYaml | edit | —, strict TaskDefinition | Task liên quan, gap import | A |
| POST P/tasks/drafts | TaskRegistryCommands.SaveAsync + SaveDraft → Definitions/SaveTaskDraft | edit | R binding refs, W c.drafts/audit via SaveDraft, create/update CAS | Task, Http | D |
| POST P/tasks/{id:guid}/publish | TaskRegistryCommands.PublishAsync → Deployment/PublishTask | publish | W e.published_versions/definition_keys/task_versions/task_permissions + c.drafts/audit, exact TaskKind/pins and deterministic version | Task, Http | P |
| PUT P/tasks/versions/{id:guid}/permission | TaskRegistryCommands.SetPermissionAsync → Governance/SetTaskPermission | project-admin | W e.task_permissions/c.audit, CAS live dispatch/release | Task, Http | G |
| GET P/mcp/servers | McpRegistryQueries.ServersAsync → Resources/ListMcpServers | project-admin | R e.mcp_servers, bounded metadata | Mcp liên quan, gap list | A |
| POST P/mcp/servers | McpRegistryService.RegisterServerAsync → Resources/RegisterMcpServer | project-admin | W e.mcp_servers/c.audit, trusted route config | Mcp | S |
| GET P/mcp/connections | McpRegistryQueries.ConnectionsAsync → Resources/ListMcpConnections | project-admin | R e.mcp_connections, credential redaction | Mcp liên quan, gap list | A |
| PUT P/mcp/connections/{id:guid} | McpRegistryService.SetConnectionAsync → Resources/SetMcpConnection | project-admin | W e.mcp_connections/c.audit, bound encrypted secret and CAS | Mcp | S |
| GET P/mcp/tools | McpRegistryQueries.ToolsAsync → Resources/ListMcpTools | project-admin | R e.mcp_tools/tool_permissions, metadata/grant | Mcp | A |
| POST P/mcp/connections/{id:guid}/discover | McpDiscovery.ListAsync → Resources/DiscoverMcpTools | project-admin | R e.mcp_connections/mcp_servers, RPC outside tx, refresh CAS if needed | Mcp liên quan, gap discovery direct | S |
| POST P/mcp/connections/{id:guid}/sync-tool | McpDiscovery.SyncAsync + McpRegistryService → Resources/SyncMcpTool | project-admin | R discovery + W e.mcp_tools/published_versions/definition_keys/task_versions/c.audit, exact revision after RPC | Mcp liên quan, gap schema drift | S |
| POST P/mcp/tools | McpRegistryService.RegisterToolAsync → Resources/RegisterMcpTool | project-admin | W e.mcp_tools/published_versions/definition_keys/task_versions/c.audit, immutable tool pin | Mcp | S |
| PUT P/mcp/tools/{id:guid}/permission | McpRegistryService.SetPermissionAsync → Governance/SetMcpToolPermission | project-admin | W e.tool_permissions/c.audit, project lock, live runtime grant | Mcp | G |
| POST P/mcp/oauth/begin | McpOAuthService.BeginAsync → Resources/BeginMcpOAuth | project-admin | W e.mcp_oauth_states, bounded expiry/encrypted session | gap | S |
| POST P/mcp/oauth/complete | McpOAuthService.CompleteAsync + McpRegistryService → Resources/CompleteMcpOAuth | project-admin | W e.mcp_oauth_states then e.mcp_connections/c.audit, consume before RPC and CAS afterward | gap | S |

### Host, health và Swagger

| Verb + route | Owner hiện tại → module/slice | Policy | R/W và runtime contract | Test | Rollback |
|---|---|---|---|---|---|
| GET /healthz | Program → host diagnostics | anonymous | —, `200 {"status":"ok"}` | gap direct | H |
| GET /readyz | OperationalEndpoints → host diagnostics | anonymous | R history từ cả hai pool, OIDC discovery, 200/503 | Browser/Compose readiness | H |
| GET /metrics | OperationalEndpoints → host diagnostics | anonymous, metrics opt-in | —, Prometheus text, excluded Swagger | gap direct | H |
| GET /swagger/v1/swagger.json | UseSwagger → host middleware | Swagger opt-in | —, OpenAPI v1 / bearer | P0, Draft | H |
| GET /swagger và /swagger/index.html cùng assets | UseSwaggerUI → host middleware | Swagger opt-in | —, route/assets middleware | Draft | H |

Tổng kiểm kê **113 khai báo nghiệp vụ**, **40 alias local/dedicated** có cùng hợp đồng, hai route health luôn map và một metrics có điều kiện. So nguồn theo verb/template và nhóm cha không thấy key trùng. OpenAPI mặc định trong fixture có **115 operation duy nhất**, bao gồm cả hai health. Alias opt-in, metrics opt-in và Swagger middleware được kiểm kê từ source. Alias chưa chạy trong fixture. Trong ma trận có 113 hàng nghiệp vụ, mỗi alias tương ứng đúng một hàng ★.

### Test tham chiếu trong ma trận

| Mã | Đường dẫn thực |
|---|---|
| P0 | [ControlP0CharacterizationTests.cs](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP0CharacterizationTests.cs) |
| Author, Draft, Directory, Model, Provider, Svc, Task, Outbox | Các file `AuthoringApiTests.cs`, `ControlPlaneDraftTests.cs`, `DirectoryAndProjectPolicyTests.cs`, `ModelEntitlementTests.cs`, `ProviderCredentialTests.cs`, `ServiceAccountTests.cs`, `TaskRegistryTests.cs`, `RunOutboxTests.cs` trong [Control Plane integration project](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests) |
| Browser | [control-smoke.mjs](../../src/ControlPlane/ControlPlane.Web/tests/control-smoke.mjs), chạy từ `src/ControlPlane/tests/run.sh` |
| Pg | [PlatformMigrationTests.cs và ScopedPersistenceTests.cs](../../src/Persistence/tests/WionAgent.Persistence.IntegrationTests) |
| Run, Consent, Recon, ToolRecon, Tenant, Http | `ControlPlaneRunTests.cs`, `ControlPlaneConsentTests.cs`, `ControlPlaneReconciliationTests.cs`, `ControlPlaneToolReconciliationTests.cs`, `MultiTenantControlPlaneTests.cs`, `DeclarativeHttpTests.cs` trong [root E2E](../../tests/WionAgent.Execution.E2E.Tests/Scenarios) |
| Budget, Mcp, Pins | `MonthlyBudgetTests.cs`, `McpRegistryTests.cs`, `AgentModelPinTests.cs`, `ModelGovernanceTests.cs`, `ModelEntitlementTests.cs` trong [root E2E Governance](../../tests/WionAgent.Execution.E2E.Tests/Scenarios/Governance) |
| Worker | `WorkerRecoveryTests.cs`, `ApprovalTests.cs`, `TemporalNotificationTests.cs`, `BoundPublishedExecutionReaderTests.cs` trong [Execution integration](../../src/ExecutionPlane/tests/WionAgent.Execution.IntegrationTests/Scenarios) |

## Mẫu hợp đồng quan sát được

- PUT draft agent với revision 0 trả 201 `{"id":"<draft>","revision":1}`. GET bằng reader trả 200 với `{"draft":{"id":"<draft>","kind":"agent","name":"<name>","revision":1,"archived":false,"publishedDeployment":null,"publishedRevision":null,"updatedAt":"<UTC>"},"definition":{"name":"<name>","…":"…"}}`. Từ scope project khác mà caller có quyền đọc trả 404 `{"title":"resource_not_found","status":404,"code":"resource_not_found",…}`. Cùng route project khác với reader không có membership trả 403. Draft CAS, audit và publish retry còn được đối chiếu bằng bộ HTTP hiện có.
- Publication mẫu là `refund-parallel`, mock, 7 nodes. Validate trả `compilerVersion` và `workflowVersionId`. Publish trực tiếp trả `{"deploymentId":"e209b140-663e-6c95-d8be-638bf1157694"}`. Detail có `deployment` camelCase, còn `manifest.Plan` và pins giữ PascalCase của canonical JSON. API process đã dừng trước khi `PublishedCatalog.ReadAsync` đọc qua role `wion_runtime` với cache mới.
- Artifact quan sát được có compiler `dag-v5`, workflow version `257a598d-7949-5e6b-c1b5-1c3d2f8f5d7d`, type `wionagent.dynamic-workflow.v4` và queue `wionagent.workflow.v4` cho scope local seed. Scoped queue naming thông thường thêm org/project suffix theo `ExecutionTopology.Queue`. Các pin agent, model, tool, policy, price lần lượt có prefix `40000000`, `50000000`, `30000000`, `70000000`, `60000000` cùng suffix `-0000-4000-8000-000000000001`. Digest `0e9767f817b13368fcfa917abe92bd8bb5276d5c0f19c81a385a7c804631bd88` khớp metadata HTTP và canonical serialization đọc lại. Reader kiểm tra version, capability pins và digest của các dependency. Test này xác minh hợp đồng publication/read, Temporal không được khởi chạy bởi fixture.

## Chênh lệch giữa source và đặc tả

| Chủ đề | Baseline và điểm bàn giao |
|---|---|
| Tổ chức code, DI và validation | Một host và thư mục `Features`, chưa có bốn module/Contracts/scanner. Endpoint map thủ công, validation inline/compiler, `IResult` ở Control Plane và `Result<T>` ở boundary dùng chung. Giữ handler và wire contract khi tiến đến từng phase. |
| EF write và scope | `ControlReadDbContext` là read-only projection. `PlatformDbContext` là context migrator. Session scope dùng `set_config(..., false)` và reset khi trả pool. Spec `SET LOCAL` là trường hợp minh hoạ. Hướng dẫn gốc vẫn yêu cầu raw SQL transactional commands cho Control Plane. P0 ghi nhận quy tắc này cùng mục tiêu EF command của spec. Các phase chuyển write phải đối chiếu hướng dẫn có hiệu lực và chứng minh parity. |
| Slice draft | Một GET chung `/drafts/{id:guid}`. Workflow/agent PUT truyền ID, expectedRevision và definition trong DTO, task draft dùng POST riêng. Publish/validate workflow draft có khóa revision. Task publish dùng project-policy lock trước draft lock và cũng ghi `published_revision`, không tạo deployment. |
| Các writer khác của publication | `DefinitionPublisher.PublishPreparedAsync` chạy trong transaction API. `PublishCapabilityInTransactionAsync` còn được task/MCP gọi. Provisioning mới ghi profile và entitlement bằng shared writer khi tạo project. Direct publish có audit mỗi lần, draft workflow replay revision cũ trả deployment đã ghi, task replay kiểm owner của capability version. |
| Quyền/locking | Publication khóa pins và quyền model/task, nhưng quyền publisher của actor chưa được recheck trong transaction ở source. Revoke deployment/knowledge cập nhật row access có điều kiện trong cùng transaction audit, không có project-policy advisory lock ngay trong handler. Cần kiểm lại quan hệ reader/writer và contract khi chuyển các route này. |
| Bề mặt ngoài mẫu module | Console access, retired credential routes 410, project operations, conversation consent, reconciliation, approvals và legacy aliases đều đang có. Knowledge chỉ có listing và access revoke trên deployment, chưa thấy API ingestion trong route map. Health/readiness/Swagger/metrics thuộc host. |
| Hạ tầng test | P0 dùng HTTP Kestrel thật, role scoped thật và local auth thật, process test được tách môi trường. WebApplicationFactory, Respawn, test nâng cấp/migrate lặp, EF parity, Roslyn và architecture gates thuộc P1 trở đi. Fixture dùng DB/container disposable, dùng GUID riêng khi ghi và teardown thay reset. |

## Lệnh chính xác và kết quả

Chạy từ root của repository. PostgreSQL fixture dùng Docker API và image `postgres:17.4`. Máy này cần quyền chạy Docker ngoài sandbox mặc định. Test P0 dùng cổng được cấp động, chỉ bind API loopback, tự provision role và dọn container. Các executable được build bởi references build-only của integration test project. [P0PostgresFixture.cs](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/P0PostgresFixture.cs) sở hữu lifecycle và cấu hình, [P0HostProcess.cs](../../src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/P0HostProcess.cs) sở hữu child process và [MigrationProcess.cs](../../src/Persistence/tests/MigrationProcess.cs) chạy migrator thật.

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore
WION_TEST_CONTROL_P0=true dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests \
  --no-build --no-restore --filter FullyQualifiedName~ControlP0CharacterizationTests \
  --logger 'console;verbosity=detailed'
bash src/ControlPlane/tests/run.sh --filter 'FullyQualifiedName!~ControlP0CharacterizationTests'
bash src/Persistence/tests/run.sh --filter FullyQualifiedName~ScopedPersistenceTests
dotnet test src/Workflow/tests/WionAgent.Workflow.UnitTests --no-build --no-restore
dotnet test src/ExecutionPlane/tests/WionAgent.Runtime.UnitTests --no-build --no-restore
dotnet format WionAgent.sln --verify-no-changes --no-restore --include \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/P0PostgresFixture.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/P0HostProcess.cs \
  src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests/ControlP0CharacterizationTests.cs
dotnet format WionAgent.sln --verify-no-changes --no-restore
```

| Kiểm tra | Kết quả quan sát được |
|---|---|
| Locked restore và build | PASS. Build 0 lỗi, 5 cảnh báo NU1903 từ dependency YamlDotNet 16.3.0 đã có. |
| PostgreSQL Testcontainers P0 | PASS, 3 pass / 0 fail / 0 skip, lần cuối 12,49 giây. Fresh migration và managed verify thành công trước khi bootstrap. |
| Control-only Compose | PASS, 19 pass / 0 fail / 0 skip. Browser smoke qua local sign-in, scoped drafts/publication, admission recovery và sign-out. |
| Scoped Persistence baseline | PASS, 1 pass / 0 fail / 0 skip. Dùng runner PostgreSQL disposable hiện có. |
| Workflow unit | PASS, 91 pass / 0 fail / 0 skip. |
| Runtime unit | PASS, 74 pass / 0 fail / 0 skip. |
| Format của ba file C# P0 | PASS. Công cụ báo workspace load warning, không có diagnostic định dạng trên file P0. |
| Format toàn solution | FAIL ngoài các file P0, exit 2 với 2.591 dòng diagnostic lỗi. Ví dụ whitespace trong `Runtime.Infrastructure/Admission/PostgresRunStore.AdmissionReader.cs`. Không sửa các lỗi format hiện hữu. |
| Đối soát nguồn | 113/113 hàng nghiệp vụ khớp verb/template trong source. Block mục 1 trùng nguyên văn và xuất hiện đúng một lần trong [AGENTS.md](../../src/ControlPlane/AGENTS.md). |

Chưa chạy `PlatformMigrationTests` (legacy/adoption, upgrade và drift), `bash src/ExecutionPlane/tests/run.sh`, `bash tests/run-e2e.sh`, và suite Identity. Các suite Temporal, OIDC thật, real-provider, vài route gaps trong ma trận và runtime legacy alias chưa được chứng minh ở P0. Coverage hiện tại là PostgreSQL thật, mock model, local auth và runtime reader độc lập. Baseline format toàn solution vẫn đỏ. Các gate P1 chưa được triển khai.

Rollback riêng P0 bằng cách gỡ ba file test, project references build-only/link/package của fixture và phần cập nhật lock file tương ứng. Hoàn nguyên bổ sung hướng dẫn/tài liệu nếu cần. Hệ thống chạy không có schema hay endpoint nào phải rollback vì P0.
