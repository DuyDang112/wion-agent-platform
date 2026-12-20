using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Shared SSRF and egress validation.</summary>
public interface IOutboundEndpointPolicy
{
    /// <summary>Check approved host, scheme, resolved IP, redirect policy; revalidate at actual connection.</summary>
    Task<Result<Uri>> ValidateAsync(ProjectScope scope, Uri uri, CancellationToken ct);
}
