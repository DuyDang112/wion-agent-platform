using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Scoped connection creation.</summary>
public interface IDbConnectionFactory
{
    /// <summary>Open connection for verified scope; caller disposes; transaction must set and verify tenant RLS.</summary>
    Task<System.Data.Common.DbConnection> OpenAsync(ProjectScope scope, CancellationToken ct);
}
