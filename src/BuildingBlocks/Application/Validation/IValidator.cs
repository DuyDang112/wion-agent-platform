using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Pure or read-only validation seam.</summary>
public interface IValidator<T>
{
    /// <summary>Return all safe validation issues; do not mutate state.</summary>
    ValueTask<IReadOnlyList<Error>> ValidateAsync(T value, CancellationToken ct);
}
