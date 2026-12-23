# Execution Plane legacy source map

These byte-for-byte snapshots preserve the 16 superseded C# files from Git
revision `e16549ced849e5c7fcef625b25d2c847445ae1c2`. Paths in the first
column are relative to `src/ExecutionPlane`. Snapshots use the folder of the
current owner and the `.cs.txt` extension under `docs/`. The runtime solution
builds the current files in the last column.

| Former source | Archived source | Current implementation |
| --- | --- | --- |
| `Runtime.Abstractions/Contracts/IRunTraceContext.cs` | [IRunTraceContext.cs](Runtime.Abstractions/Execution/IRunTraceContext.cs.txt) | [BoundActivityContext](../../../src/ExecutionPlane/Runtime.Abstractions/Execution/BoundActivityContext.cs) |
| `Runtime.Abstractions/Execution/DefaultExecutionProfile.cs` | [DefaultExecutionProfile.cs](Runtime.Infrastructure/Publication/DefaultExecutionProfile.cs.txt) | [BootstrapProviderProfiles](../../../src/ExecutionPlane/Runtime.Infrastructure/Publication/BootstrapProviderProfiles.cs) |
| `Runtime.Abstractions/Models/ToolRequest.cs` | [ToolRequest.cs](Runtime.Abstractions/Tools/ToolRequest.cs.txt) | [IToolInvoker](../../../src/ExecutionPlane/Runtime.Abstractions/Tools/IToolInvoker.cs) |
| `Runtime.Infrastructure/Dynamic/Execution/DynamicNodeExecutor.cs` | [DynamicNodeExecutor.cs](Runtime.Core/Execution/DynamicNodeExecutor.cs.txt) | [StepExecutionPipeline](../../../src/ExecutionPlane/Runtime.Core/Execution/StepExecutionPipeline.cs) |
| `Runtime.Infrastructure/Dynamic/Execution/PinnedTaskReader.cs` | [PinnedTaskReader.cs](Runtime.Infrastructure/Execution/PinnedTaskReader.cs.txt) | [DynamicStepPreparation](../../../src/ExecutionPlane/Runtime.Infrastructure/Execution/DynamicStepPreparation.cs) |
| `Runtime.Infrastructure/Tasks/HttpTaskToolInvoker.cs` | [HttpTaskToolInvoker.cs](Runtime.Infrastructure/ToolCalls/Connectors/Http/HttpTaskToolInvoker.cs.txt) | [HttpTaskAdapter](../../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/Connectors/Http/HttpTaskAdapter.cs) |
| `Runtime.Infrastructure/Tools/Connectors/ExternalToolInvoker.cs` | [ExternalToolInvoker.cs](Runtime.Infrastructure/ToolCalls/Connectors/ExternalToolInvoker.cs.txt) | [FixedConnectorAdapter](../../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/Connectors/FixedConnectorAdapter.cs) |
| `Runtime.Infrastructure/Tools/Registry/RegisteredMcpToolInvoker.cs` | [RegisteredMcpToolInvoker.cs](Runtime.Infrastructure/ToolCalls/Connectors/Mcp/RegisteredMcpToolInvoker.cs.txt) | [RegisteredMcpToolAdapter](../../../src/ExecutionPlane/Runtime.Infrastructure/ToolCalls/Connectors/Mcp/RegisteredMcpToolAdapter.cs) |
| `Runtime.MAF/Agents/MafPrompt.cs` | [MafPrompt.cs](Runtime.Models/Gateway/MafPrompt.cs.txt) | [ModelPrompt](../../../src/ExecutionPlane/Runtime.Models/Gateway/ModelPrompt.cs) |
| `Runtime.MAF/Contracts/IMafAgentInvoker.cs` | [IMafAgentInvoker.cs](Runtime.MAF/Runtime/IMafAgentInvoker.cs.txt) | [MafAgentRuntime](../../../src/ExecutionPlane/Runtime.MAF/Runtime/MafAgentRuntime.cs) |
| `Runtime.MAF/Contracts/IModelProviderClient.cs` | [IModelProviderClient.cs](Runtime.Models/Providers/IModelProviderClient.cs.txt) | [IModelProvider](../../../src/ExecutionPlane/Runtime.Models/Providers/IModelProvider.cs) |
| `Runtime.MAF/Contracts/IModelProviderPreflight.cs` | [IModelProviderPreflight.cs](Runtime.Models/Providers/IModelProviderPreflight.cs.txt) | [IModelProvider](../../../src/ExecutionPlane/Runtime.Models/Providers/IModelProvider.cs) |
| `Runtime.MAF/Runtime/MafAgentInvoker.cs` | [MafAgentInvoker.cs](Runtime.MAF/Runtime/MafAgentInvoker.cs.txt) | [MafAgentRuntime](../../../src/ExecutionPlane/Runtime.MAF/Runtime/MafAgentRuntime.cs) |
| `Runtime.Temporal/Dynamic/DynamicWorkflow.Approval.cs` | [DynamicWorkflow.Approval.cs](Runtime.Temporal/Workflows/DynamicWorkflow.Approval.cs.txt) | [ApprovalWait](../../../src/ExecutionPlane/Runtime.Temporal/Workflows/ApprovalWait.cs) |
| `Workers/Execution.Task.Worker/ReadOnlyOrderTool.cs` | [ReadOnlyOrderTool.cs](Runtime.Tasks/Connectors/ReadOnlyOrderTool.cs.txt) | [GovernedToolTaskExecutor](../../../src/ExecutionPlane/Runtime.Tasks/Connectors/GovernedToolTaskExecutor.cs) |
| `Workers/Execution.Task.Worker/TaskWorkerOptions.cs` | [TaskWorkerOptions.cs](Runtime.Temporal/Hosting/TaskWorkerOptions.cs.txt) | [TaskPoolWorkerSlots](../../../src/ExecutionPlane/Runtime.Temporal/Hosting/TaskPoolWorkerSlots.cs) |

## Compatibility and transaction boundaries

- Activity trace metadata travels with the immutable bound context. The
  Temporal activity scope reads it after binding the exact project, run, and
  attempt. This preserves INV-02, INV-03, INV-06–08, and INV-19.
- The Core pipeline replays the committed step receipt or runs the verified
  attempt. Infrastructure owns preparation, the release-policy lock order,
  receipt and artifact commit, cursor movement, and terminal memory CAS.
  These boundaries preserve INV-08 and INV-12–17.
- Models and Tools coordinate external calls using their separate PostgreSQL
  receipts. Mandatory live provider preflight, pinned pricing, live connector
  grants, and exact mutation approval gate the committed permits. Budget reserve
  and settlement retain the existing ledger and unknown outcome behavior.
  These boundaries preserve INV-09–12 and INV-14.
- The split Workflow Worker remains the rollback host. It compiles the same
  control activity source as Task Worker. The platform drain procedure governs
  switching deployment artifacts and pollers. The registered workflow and
  activity names, queue families, approval commands, and persisted payloads
  follow the existing `dag-v5` contract. These boundaries preserve INV-01,
  INV-03–05, INV-16, INV-18, and INV-20.

[Current layout](../../../src/ExecutionPlane/architecture.md#source-layout) ·
[Execution Plane test runner](../../../src/ExecutionPlane/tests/run.sh)

## Verification

- Locked solution restore and build passed. All 16 snapshots match their Git blobs.
- The runtime unit suite passed 74 cases, including the 12 migrated source path
  checks. The scoped C# formatter check passed.
- The filtered Execution Plane runner passed 35 cases on disposable PostgreSQL
  and Temporal. Coverage includes scoped published reads, step transaction
  faults, receipt replay, worker cutover and rollback, parallel recovery,
  advanced agent execution, provider rotation, and budget accounting.
