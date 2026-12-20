using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Business.Sdk;

public sealed record BusinessActivityContext(ExecutionScope Scope, Guid CapabilityVersionId);

public interface IBusinessActivity<TInput, TOutput>
{
    Task<Result<TOutput>> ExecuteAsync(BusinessActivityContext context, TInput input, CancellationToken ct);
}
