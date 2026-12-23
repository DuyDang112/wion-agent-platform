using Microsoft.AspNetCore.Http;

namespace WionAgent.ControlPlane.Governance.Infrastructure;

public interface IGovernanceRequestAccess
{
    bool IsPlatformAdmin(HttpContext http);

    bool IsOrganizationVisible(HttpContext http);

    bool IsHuman(HttpContext http);
}
