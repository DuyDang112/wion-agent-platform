using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class ConsoleAuthorization
{
    internal static async Task<bool> AllowsAsync(
        IAuthorizationService authorization,
        HttpContext http,
        string policy) =>
        (await authorization.AuthorizeAsync(http.User, http, policy)).Succeeded;
}
