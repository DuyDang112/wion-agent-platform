using System.Text.Json;

namespace WionAgent.Identity.Api;

internal sealed record MachineClientProfile(string ClientId, string Scope, string Resource, Guid OrganizationId, Guid ProjectId, string SecretEnv)
{
    internal bool Valid => ClientId is { Length: >= 1 and <= 128 } && !IdentitySettings.IsHumanClient(ClientId) && ClientId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
        Scope is { Length: >= 1 and <= 128 } && Scope.StartsWith("mcp_", StringComparison.Ordinal) && Scope.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        Resource is { Length: >= 1 and <= 512 } && Resource != IdentitySettings.ApiResource &&
        OrganizationId != Guid.Empty && ProjectId != Guid.Empty &&
        SecretEnv is { Length: >= 1 and <= 128 } && SecretEnv.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}

internal sealed record IdentitySettings(Uri Issuer, Uri Redirect, Uri? WebLogoutRedirect, bool Development, IReadOnlyDictionary<string, MachineClientProfile> Machines)
{
    internal const string ApiScope = "wionagent_api";
    internal const string ApiResource = "wionagent-api";
    internal const string WebClient = "wionagent-web";
    internal const string ConsoleClient = "wionagent-identity-console";
    internal const string ConsolePath = "/identity/";
    internal const string ConsoleCallbackPath = ConsolePath + "callback";

    internal Uri ConsoleRedirect => new(Issuer, ConsoleCallbackPath);
    internal Uri ConsoleLogoutRedirect => new(Issuer, ConsolePath);
    internal static bool IsHumanClient(string? clientId) => clientId is WebClient or ConsoleClient;

    internal static IdentitySettings Load(IConfiguration config)
    {
        bool dev = config.GetValue<bool>("WION_IDENTITY_DEVELOPMENT");
        if (dev && config.GetValue<bool>("WION_PRODUCTION")) throw new InvalidOperationException("Development identity is forbidden in production.");
        if (!Uri.TryCreate(config["WION_IDENTITY_ISSUER"], UriKind.Absolute, out var issuer) ||
            !Uri.TryCreate(config["WION_IDENTITY_REDIRECT_URI"], UriKind.Absolute, out var redirect) ||
            issuer.UserInfo.Length != 0 || issuer.Query.Length != 0 || issuer.Fragment.Length != 0 || issuer.AbsolutePath != "/" ||
            redirect.UserInfo.Length != 0 || redirect.Fragment.Length != 0 ||
            !Secure(issuer, dev) || !Secure(redirect, dev))
            throw new InvalidOperationException("Configure identity issuer and exact HTTPS redirect URI (loopback HTTP only in explicit development).");
        Uri? webLogoutRedirect = null;
        if (config["WION_IDENTITY_WEB_LOGOUT_REDIRECT_URI"] is { } logout &&
            (!Uri.TryCreate(logout, UriKind.Absolute, out webLogoutRedirect) || webLogoutRedirect.UserInfo.Length != 0 ||
             webLogoutRedirect.Query.Length != 0 || webLogoutRedirect.Fragment.Length != 0 ||
             !Secure(webLogoutRedirect, dev) || webLogoutRedirect.GetLeftPart(UriPartial.Authority) != redirect.GetLeftPart(UriPartial.Authority)))
            throw new InvalidOperationException("Configure an exact web logout redirect on the same origin as the web callback.");
        var machines = JsonSerializer.Deserialize<MachineClientProfile[]>(config["WION_IDENTITY_MCP_CLIENTS_JSON"] ?? "[]",
            new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        if (machines.Length > 1000 || machines.Any(x => x is null || !x.Valid) ||
            machines.Select(x => x.ClientId).Distinct(StringComparer.Ordinal).Count() != machines.Length)
            throw new InvalidOperationException("Invalid machine client profile configuration.");
        return new(issuer, redirect, webLogoutRedirect, dev, machines.ToDictionary(x => x.ClientId, StringComparer.Ordinal));
    }
    private static bool Secure(Uri uri, bool dev) => uri.Scheme == "https" || dev && uri.Scheme == "http" && uri.IsLoopback;
}
