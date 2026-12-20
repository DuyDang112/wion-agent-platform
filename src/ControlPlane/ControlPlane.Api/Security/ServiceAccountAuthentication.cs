using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace WionAgent.ControlPlane.Api.Security;

internal sealed class ServiceAccountAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, ControlConnectionPool pool)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string SchemeName = "ServiceAccount";
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers.Authorization.Count != 1 || Request.Headers.Authorization[0] is not { Length: 175 } header ||
            !header.StartsWith("Bearer wisa.", StringComparison.Ordinal))
            return AuthenticateResult.Fail("Invalid service credential.");
        var token = header[7..];
        var pieces = token.Split('.');
        if (pieces.Length != 5 || !Guid.TryParseExact(pieces[1], "N", out var org) ||
            !Guid.TryParseExact(pieces[2], "N", out var project) || !Guid.TryParseExact(pieces[3], "N", out var account) ||
            pieces[4].Length != 64 || !pieces[4].All(Uri.IsHexDigit) ||
            org == Guid.Empty || project == Guid.Empty || account == Guid.Empty ||
            !Guid.TryParse(Request.RouteValues["org"]?.ToString(), out var routeOrg) || routeOrg != org ||
            !Guid.TryParse(Request.RouteValues["project"]?.ToString(), out var routeProject) || routeProject != project)
            return AuthenticateResult.Fail("Invalid service credential.");
        await using var c = await pool.OpenAsync(org, project, Context.RequestAborted);
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT s.token_hash,r.permissions FROM control.service_accounts s JOIN control.project_roles r
            ON r.org=s.org AND r.project=s.project AND r.id=s.role_id
            JOIN execution.projects p ON p.org=s.org AND p.project=s.project
            WHERE s.org=@org AND s.project=@project AND s.id=@id AND s.enabled AND p.active AND s.expires_at>clock_timestamp()
            """, ("org", org), ("project", project), ("id", account));
        await using var reader = await cmd.ExecuteReaderAsync(Context.RequestAborted);
        if (!await reader.ReadAsync(Context.RequestAborted) ||
            !CryptographicOperations.FixedTimeEquals(reader.GetFieldValue<byte[]>(0), LocalCredentials.Hash(token)))
            return AuthenticateResult.Fail("Invalid service credential.");
        var claims = new List<Claim> { new("sub", $"service:{account:N}") };
        claims.AddRange(reader.GetFieldValue<string[]>(1).Select(p => new Claim("wion_permission", p)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }
}
