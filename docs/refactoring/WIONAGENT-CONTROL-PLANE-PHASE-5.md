# Control Plane P5 — Governance

P5 chuyển **48 operation** sang Governance theo [inventory P0](WIONAGENT-CONTROL-PLANE-PHASE-0.md) và dùng lại các
ranh giới của [P4](WIONAGENT-CONTROL-PLANE-PHASE-4.md). `V` là `/v1`, `O` là
`V/organizations/{org}` và `P` là `O/projects/{project}`.
OpenAPI từ host P4 và P5 trùng nhau khi parse JSON, gồm 95 path, 115 operation và 110 schema.

| Nhóm | Route Governance |
|---|---|
| Directory | `V/organizations/`, `O`, `O/projects`, `P/` |
| Membership và console access | `O/members`, `P/members`, `V/access`, `O/access`, `P/access` |
| Policy, role và service account | `P/settings`, `P/governance/roles[/id]`, `P/governance/role-bindings`, `P/governance/service-accounts` cùng rotate và revoke |
| Budget và audit | `O/budget`, `O/budget/monthly`, `O/budget/monthly/projects`, `P/finops/budget`, `P/finops/monthly/`, `P/finops/runs/{run}/ledger`, `O/audit`, `P/audit` |
| Model governance | `V/platform/model-versions/audit`, toggle platform version, `O/model-entitlements`, `P/model-entitlements`, alias `P/model-versions` |
| Resource grants | `P/tasks/versions/{id}/permission`, `P/mcp/tools/{id}/permission`, `P/connections/{id}/state`, `P/deployments/{id}/knowledge/{document}/revoke` |

Admission settings được cấu hình ở Governance. Execution Plane tiếp tục dùng chính bảng này
khi admission và dispatch. Operation snapshot, publication, admission và deployment revoke tiếp
tục qua owner hiện có. Worker SQL, ledger và reservation writer giữ nguyên.

## Transaction owner và thứ tự khóa

| Use case | Owner và ràng buộc |
|---|---|
| Create organization / project | Handler sở hữu một transaction trên Control-role connection đã bind scope. Project được insert trước để trigger seed settings. Directory, budget, worker assignment, profile seed, exact model grants, settings defaults và audit cùng commit. Shared writer seed qua connection và transaction của handler. |
| Directory, memberships, roles và service accounts | Governance giữ organization row lock trong lúc đối chiếu admin live, kiểm tra điều kiện và lưu audit. Membership revoke tác động đến request tiếp theo. Token runtime được kiểm qua account, role, scope và expiry live. Issue/rotate trả secret một lần, DB chỉ giữ hash. |
| Project settings, model và resource grants | Project mutation có kiểm admin dùng directory lock rồi project-policy lock khi baseline yêu cầu. Project model entitlement lấy model lock sau project-policy lock. Toggle platform và org model entitlement tiếp tục lấy exclusive lock theo model version. Knowledge revoke giữ CAS theo enabled flag và audit nguyên tử. |
| Lifetime cap | Governance cập nhật riêng `limit_usd` qua một EF UPDATE có expected cap và điều kiện theo spent/reserved hiện tại. UPDATE và audit cùng transaction. PostgreSQL recheck predicate sau khi một transaction đang giữ lifetime row kết thúc. |
| Monthly cap | Governance lấy directory lock rồi khóa lifetime row trước khi đọc monthly row, so revision và rule spent + reserved. Cap và audit cùng commit. Execution writer lock run, org rồi project và append ledger để trigger cập nhật monthly balances. |

Domain chứa invariant của policy, số tiền và kỳ UTC, revision, role whitelist, last-admin,
subject và thời hạn credential. Write context từ shared Data reuse mapping chuẩn và provider
concurrency token. Các read tổ chức/project có scope từ route và principal đã xác thực.
Có kiểm tra ở write context cho field budget được phép ghi và scope phù hợp. Ledger được chiếu
bằng read-only context.

## Ngoại lệ SQL và rollback

| Owner | Ngoại lệ SQL |
|---|---|
| Shared Data | `set_config` bind scope với RLS và `FOR UPDATE` cho directory/lifetime row. LINQ và EF update dùng chung connection/transaction với khóa. |
| Shared Data | `control.list_organizations` và `control.monthly_project_costs` là hàm SECURITY DEFINER hiện hành cho quyền nhìn ngoài một project. Query EF gọi hàm có tham số và giữ paging hiện hữu. `control.has_custom_membership` được ánh xạ trong LINQ. |
| Shared Data | `execution.assign_worker_templates` giữ pool lock, kiểm capacity và cấp credential assignment nguyên tử. DateTime từ `clock_timestamp()` giữ mốc cấp và revoke service account. |
| Shared Data | `INSERT ... ON CONFLICT DO NOTHING` khi cấp project model entitlement giữ idempotence của hai immutable snapshot đã cùng dùng với publisher. Đọc lại exact kind, ID, bytes và digest trong transaction trước khi ghi grant. |
| Runtime primitives | Shared project/model advisory locks, scope/lease checks, profile và entitlement seed, reservation, claim và append ledger tiếp tục dùng primitive hiện tại. DB trigger áp dụng monthly usage giữ nguyên. |

Rollback bằng binary P4 hoặc trả từng nhóm route về handler cũ. Schema, migration history, immutable
pins, audit và ledger đã commit đều đọc được từ P4. Credential đã revoke giữ trạng thái đã commit.
Việc rollback chỉ cần đổi binary hoặc route registration trên dữ liệu hiện tại.

## Kiểm thử

```bash
dotnet restore WionAgent.sln --locked-mode
dotnet build WionAgent.sln --no-restore
WION_TEST_CONTROL_P0=true WION_TEST_CONTROL_P1=true \
  dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.IntegrationTests --no-build --no-restore \
  --filter 'Phase=P1|Phase=P2|Phase=P3|Phase=P4|Phase=P5|FullyQualifiedName~ControlP0CharacterizationTests'
dotnet test src/ControlPlane/tests/WionAgent.ControlPlane.ArchitectureTests --no-build --no-restore
WION_TEST_CONTROL_P1=true dotnet test src/Persistence/tests/WionAgent.Persistence.IntegrationTests \
  --no-build --no-restore --filter 'Phase=P1|Phase=P4'
bash src/Persistence/tests/run.sh \
  --filter 'FullyQualifiedName~PlatformMigrationTests|FullyQualifiedName~ScopedPersistenceTests'
bash src/ControlPlane/tests/run.sh \
  --filter 'FullyQualifiedName!~ControlP0CharacterizationTests&FullyQualifiedName!~ControlP1HttpTests&FullyQualifiedName!~ControlP2&FullyQualifiedName!~ControlP3&FullyQualifiedName!~ControlP4&FullyQualifiedName!~ControlP5'
dotnet format WionAgent.sln --verify-no-changes --no-restore
```

P5 dùng PostgreSQL Testcontainers đã migrate, role `wion_control` cho API và `wion_runtime` cho
model claim. Budget test dùng binding/activity preparation và `PostgresModelCallStore.ClaimAsync`
thật. Trigger deferred trên database riêng giữ claim ở commit cho đến khi request hạ cap thực sự
đợi lifetime lock. Sau khi giải khóa, trạng thái bền vững gồm cap cũ, held đúng giá pin, một ledger
entry và không phát sinh spent. Provisioning dùng trigger settings đã triển khai và lỗi giả lập
trên lần ghi directory để xác nhận rollback. Audit fault được bơm ở commit khi đổi grant.

| Kiểm tra | Kết quả |
|---|---|
| Locked restore và build, SDK 10.0.405 | Pass, 0 lỗi. Build báo 10 cảnh báo NU1903 từ YamlDotNet 16.3.0 đang pin. |
| P0–P5 PostgreSQL Testcontainers | 36 pass, 0 fail, 0 skip, gồm 6 ca P5. |
| Architecture và Roslyn style | 62 pass, 0 fail, 0 skip. |
| Definitions Domain và Workflow compiler unit | 10 và 91 pass, 0 fail, 0 skip. |
| Persistence Testcontainers | 10 pass, 0 fail, 0 skip. |
| Legacy migration và scoped PostgreSQL Compose | 3 pass, 0 fail, 0 skip. |
| Control Plane HTTP và browser Compose | 19 pass, 0 fail, 0 skip. Browser smoke pass. |
| Format các file P5 | Pass. |
| Format toàn solution | Exit 2 với 1.551 diagnostic có sẵn, giảm 601 so với P4. Đối chiếu theo file và message ghi nhận 0 diagnostic mới. |

Các lượt kiểm tra có tổng cộng 231 ca xUnit pass. Lượt P5 tập trung Control Plane, PostgreSQL
và model claim của runtime. Root E2E với OIDC thật, worker Temporal và provider thật nằm ngoài
lượt kiểm chứng này.
