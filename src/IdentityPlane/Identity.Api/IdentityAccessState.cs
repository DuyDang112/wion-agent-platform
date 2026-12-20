using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace WionAgent.Identity.Api;

internal sealed class IdentityAccessState(UserManager<IdentityUser> users, IOpenIddictApplicationManager applications,
    IdentitySettings settings) : IOpenIddictServerHandler<HandleIntrospectionRequestContext>
{
    internal const string Session = "wion_session_version";
    internal const string ClientRevision = "wion_client_revision";

    internal static string SessionVersion(string stamp) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)));

    internal static async Task<bool> IsCurrentAsync(ClaimsPrincipal principal, UserManager<IdentityUser> users, IdentityUser user) =>
        !await users.IsLockedOutAsync(user) && principal.GetClaim(Session) == SessionVersion(await users.GetSecurityStampAsync(user));

    public async ValueTask HandleAsync(HandleIntrospectionRequestContext context)
    {
        if (context.GenericTokenPrincipal is not { } principal || principal.GetClaim(Claims.Subject) is not { } subject)
            return;
        if (principal.GetClaim("wion_actor_type") == "machine")
        {
            var registration = subject.StartsWith("service:", StringComparison.Ordinal) ?
                await IdentityAdministration.ReadMachineAsync(applications, settings, subject[8..], context.CancellationToken) : null;
            if (registration is null || principal.GetClaim(ClientRevision) != registration.Revision.ToString(CultureInfo.InvariantCulture))
                context.Reject(Errors.InvalidToken);
        }
        else if (principal.GetClaim("wion_actor_type") == "human" &&
            (await users.FindByIdAsync(subject) is not { } user || !await IsCurrentAsync(principal, users, user)))
        {
            context.Reject(Errors.InvalidToken);
        }
    }
}
