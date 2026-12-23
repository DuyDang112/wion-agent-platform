using System.Data.Common;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public interface IResourceAdministration
{
    Task<bool> LockAdminAsync(
        DbConnection connection,
        DbTransaction transaction,
        ProjectScope scope,
        string actor,
        CancellationToken cancellationToken);
}
