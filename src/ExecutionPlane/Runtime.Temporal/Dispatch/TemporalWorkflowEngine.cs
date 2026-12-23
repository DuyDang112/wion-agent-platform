using WionAgent.Runtime.Abstractions.Dynamic;
using System.Security.Cryptography;
using System.Text.Json;
using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Exceptions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using ContractHandle = WionAgent.Runtime.Abstractions.WorkflowHandle;
namespace WionAgent.Runtime.Temporal;

public sealed class TemporalWorkflowEngine(ITemporalClient client, IWorkflowAdmissionReader admission) : IWorkflowEngine
{
    public async Task<Result<ContractHandle>> StartAsync(WorkflowStart request, CancellationToken ct)
    {
        var admitted = await admission.GetAdmittedAsync(request.Scope, request.RunId, ct);
        if (!request.Dynamic || admitted?.Start != request)
            return RuntimeErrors.Fail<ContractHandle>("workflow_start_denied", ErrorKind.Forbidden);
        if (request.WorkflowType != DynamicExecution.WorkflowType)
        {
            return RuntimeErrors.Fail<ContractHandle>("workflow_type_denied", ErrorKind.Forbidden);
        }

        var id = ExecutionTopology.WorkflowId(request.Scope, request.RunId);
        var admissionDigest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        if (admitted.TemporalRunId is { } mapped)
            return Result<ContractHandle>.Success(new(request.RunId, id, mapped));
        if (admitted.Status is not ("accepted" or "running" or "cancel_requested"))
            return RuntimeErrors.Fail<ContractHandle>("workflow_terminal", ErrorKind.Conflict);
        try
        {
            var options = new WorkflowOptions(id, ExecutionTopology.Queue(request.Scope, ExecutionTopology.WorkflowQueue))
            {
                IdReusePolicy = WorkflowIdReusePolicy.RejectDuplicate,
                IdConflictPolicy = WorkflowIdConflictPolicy.Fail,
                Memo = new Dictionary<string, object> { { "wion_admission", admissionDigest } },
                Rpc = new RpcOptions { CancellationToken = ct }
            };
            var handle = await client.StartWorkflowAsync(
                DynamicExecution.WorkflowType,
                [request],
                options);
            var resultRunId = handle.ResultRunId;
            return Result<ContractHandle>.Success(new(request.RunId, id, resultRunId));
        }
        catch (WorkflowAlreadyStartedException ex) when (ex.WorkflowId == id)
        {
            var description = await client.GetWorkflowHandle(id, ex.RunId).DescribeAsync(new()
            {
                Rpc = new RpcOptions { CancellationToken = ct }
            });
            return description.WorkflowType == DynamicExecution.WorkflowType
                && description.Memo.TryGetValue("wion_admission", out var memo) && await memo.ToValueAsync<string>() == admissionDigest
                ? Result<ContractHandle>.Success(new(request.RunId, id, ex.RunId))
                : RuntimeErrors.Fail<ContractHandle>("workflow_id_conflict", ErrorKind.Conflict);
        }
    }
    public async Task<WorkflowExecutionResult> WaitAsync(ContractHandle handle, CancellationToken ct) =>
        await client.GetWorkflowHandle(handle.WorkflowId, handle.TemporalRunId).GetResultAsync<WorkflowExecutionResult>(rpcOptions: new RpcOptions { CancellationToken = ct });
    public async Task<Result<Unit>> SignalAsync(ProjectScope scope, Guid runId, WorkflowSignal signal, CancellationToken ct)
    {
        if (signal.Name != DynamicExecution.ApprovalSignal || signal.PayloadJson.Length > 512 ||
            Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(signal.PayloadJson))) != signal.PayloadHash)
            return RuntimeErrors.Fail<Unit>("signal_invalid", ErrorKind.Forbidden);
        ApprovalNotice? notice;
        try
        {
            notice = JsonSerializer.Deserialize<ApprovalNotice>(signal.PayloadJson);
        }
        catch (JsonException) { return RuntimeErrors.Fail<Unit>("signal_invalid"); }
        return notice is not null && notice.CommandId == signal.CommandId
            ? await NotifyApprovalAsync(scope, runId, notice, false, ct)
            : RuntimeErrors.Fail<Unit>("signal_invalid");
    }

    public async Task<Result<Unit>> NotifyApprovalAsync(ProjectScope scope, Guid runId, ApprovalNotice notice,
        bool useUpdate, CancellationToken ct)
    {
        var run = await admission.GetAdmittedAsync(scope, runId, ct);
        if (run is null || !run.Start.Dynamic || run.TemporalRunId is null || notice.CommandId == Guid.Empty ||
            notice.NodeId is not { Length: >= 1 and <= 64 })
            return RuntimeErrors.Fail<Unit>("approval_engine_unmapped", ErrorKind.Unavailable);
        // The decision already committed; a canceled/closed engine needs no wake-up.
        if (run.Status is not ("accepted" or "running"))
            return Result<Unit>.Success(default);
        var handle = client.GetWorkflowHandle(ExecutionTopology.WorkflowId(scope, runId), run.TemporalRunId);
        var rpc = new RpcOptions { CancellationToken = ct };
        var description = await handle.DescribeAsync(new()
        {
            Rpc = rpc
        });
        if (description.WorkflowType != DynamicExecution.WorkflowType || run.Start.WorkflowType != description.WorkflowType)
            return RuntimeErrors.Fail<Unit>("approval_workflow_type_denied", ErrorKind.Forbidden);
        if (description.Status != WorkflowExecutionStatus.Running)
            return Result<Unit>.Success(default);
        if (useUpdate)
            _ = await handle.ExecuteUpdateAsync<bool>(DynamicExecution.ApprovalUpdate, [notice],
                new()
                {
                    Id = notice.CommandId.ToString("N"),
                    Rpc = rpc
                });
        else
            await handle.SignalAsync(DynamicExecution.ApprovalSignal, [notice], new()
            {
                Rpc = rpc
            });
        return Result<Unit>.Success(default);
    }

    public async Task<Result<Unit>> RequestCancellationAsync(ProjectScope scope, Guid runId, Guid commandId, CancellationToken ct)
    {
        var run = await admission.GetAdmittedAsync(scope, runId, ct);
        if (run is null || commandId == Guid.Empty || run.CancellationCommandId != commandId || run.TemporalRunId is null)
            return RuntimeErrors.Fail<Unit>("cancel_engine_unmapped", ErrorKind.Unavailable);
        var handle = client.GetWorkflowHandle(ExecutionTopology.WorkflowId(scope, runId), run.TemporalRunId);
        // Repeated cancel requests for the same closed engine run do not create a new execution.
        var description = await handle.DescribeAsync(new()
        {
            Rpc = new RpcOptions { CancellationToken = ct }
        });
        if (description.WorkflowType != DynamicExecution.WorkflowType || run.Start.WorkflowType != description.WorkflowType)
        {
            return RuntimeErrors.Fail<Unit>("cancel_workflow_type_denied", ErrorKind.Forbidden);
        }

        if (description.Status == WorkflowExecutionStatus.Running)
            await handle.CancelAsync(new()
            {
                Rpc = new RpcOptions { CancellationToken = ct }
            });
        return Result<Unit>.Success(default);
    }
    public async Task<Result<WorkflowSnapshot>> InspectAsync(ProjectScope scope, Guid runId, CancellationToken ct)
    {
        var run = await admission.GetAdmittedAsync(scope, runId, ct);
        if (run is null || run.TemporalRunId is null)
            return RuntimeErrors.Fail<WorkflowSnapshot>("workflow_engine_unmapped", ErrorKind.NotFound);
        var id = ExecutionTopology.WorkflowId(scope, runId);
        var d = await client.GetWorkflowHandle(id, run.TemporalRunId).DescribeAsync(new()
        {
            Rpc = new RpcOptions { CancellationToken = ct }
        });
        if (d.WorkflowType != DynamicExecution.WorkflowType || run.Start.WorkflowType != d.WorkflowType)
        {
            return RuntimeErrors.Fail<WorkflowSnapshot>("inspect_workflow_type_denied", ErrorKind.Forbidden);
        }

        var status = d.Status switch
        {
            WorkflowExecutionStatus.Completed => RunStatus.Completed,
            WorkflowExecutionStatus.Canceled => RunStatus.Canceled,
            WorkflowExecutionStatus.Failed or WorkflowExecutionStatus.Terminated => RunStatus.Failed,
            WorkflowExecutionStatus.TimedOut => RunStatus.TimedOut,
            _ => RunStatus.Running
        };
        return Result<WorkflowSnapshot>.Success(new(new(runId, id, run.TemporalRunId), status, 0, DateTimeOffset.UtcNow));
    }
}
