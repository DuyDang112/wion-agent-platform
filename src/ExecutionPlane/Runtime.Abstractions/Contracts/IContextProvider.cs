using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Context retrieval boundary, outside workflow replay.</summary>
public interface IContextProvider
{
    /// <summary>ACL-filter retrieval, enforce token budget, provenance and redaction.</summary>
    Task<Result<ContextBundle>> AssembleAsync(ContextRequest request, CancellationToken ct);
}
