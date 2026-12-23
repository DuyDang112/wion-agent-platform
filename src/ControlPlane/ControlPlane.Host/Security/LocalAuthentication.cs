using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Host.Security;

internal sealed record LocalCredentials((string Role, byte[] Hash)[] Entries)
{
    internal static LocalCredentials Load(IConfiguration config)
    {
        var entries = new[] { "reader", "editor", "publisher", "operator", "platform-admin" }
            .Select(role =>
            {
                var value = config[$"WION_API_{role.ToUpperInvariant().Replace('-', '_')}_TOKEN"];
                if (value is not { Length: >= 32 and <= 512 }) throw new InvalidOperationException($"Configure distinct API {role} token.");
                return (role, Hash(value));
            }).ToArray();
        if (entries.Select(e => Convert.ToHexString(e.Item2)).Distinct().Count() != entries.Length)
            throw new InvalidOperationException("Local API role tokens must be distinct.");
        return new(entries);
    }
    internal static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}

internal sealed class LocalAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, LocalCredentials credentials) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var headers = Request.Headers.Authorization;
        if (headers.Count != 1 || headers[0] is not { Length: > 7 and <= 519 } value || !value.StartsWith("Bearer ", StringComparison.Ordinal))
            return Task.FromResult(AuthenticateResult.NoResult());
        var hash = LocalCredentials.Hash(value[7..]);
        string? role = null;
        foreach (var entry in credentials.Entries)
            if (CryptographicOperations.FixedTimeEquals(hash, entry.Hash)) role = entry.Role;
        if (role is null) return Task.FromResult(AuthenticateResult.Fail("Invalid token."));
        Claim[] claims = [new("sub", "local:" + role)];
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
    }
}
