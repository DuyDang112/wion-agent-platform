using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Host.Security;

internal sealed class ServiceAccountAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ServiceAccountAuthenticator authenticator)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string SchemeName = "ServiceAccount";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers.Authorization.Count != 1 || Request.Headers.Authorization[0] is not { Length: 175 } header ||
            !header.StartsWith("Bearer wisa.", StringComparison.Ordinal))
        {
            return AuthenticateResult.Fail("Invalid service credential.");
        }

        var token = header[7..];
        var pieces = token.Split('.');
        if (pieces.Length != 5 || !Guid.TryParseExact(pieces[1], "N", out var org) ||
            !Guid.TryParseExact(pieces[2], "N", out var project) || !Guid.TryParseExact(pieces[3], "N", out var account) ||
            pieces[4].Length != 64 || !pieces[4].All(Uri.IsHexDigit) ||
            org == Guid.Empty || project == Guid.Empty || account == Guid.Empty ||
            !Guid.TryParse(Request.RouteValues["org"]?.ToString(), out var routeOrg) || routeOrg != org ||
            !Guid.TryParse(Request.RouteValues["project"]?.ToString(), out var routeProject) || routeProject != project)
        {
            return AuthenticateResult.Fail("Invalid service credential.");
        }

        var credential = await authenticator.AuthenticateAsync(
            new ProjectScope(org, project),
            account,
            token,
            Context.RequestAborted);
        if (credential is null)
        {
            return AuthenticateResult.Fail("Invalid service credential.");
        }

        var claims = new List<Claim>
        {
            new("sub", $"service:{account:N}"),
            new("wion_credential_revision", credential.Revision.ToString(CultureInfo.InvariantCulture))
        };
        claims.AddRange(credential.Permissions.Select(p => new Claim("wion_permission", p)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }
}
