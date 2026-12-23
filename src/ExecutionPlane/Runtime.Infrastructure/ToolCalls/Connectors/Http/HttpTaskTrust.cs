using System.Text;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

public static class HttpTaskTrust
{
    internal static HttpClient CreateClient() =>
        McpEgress.CreateClient("WION_TASK_ALLOW_LOCAL_HTTP", "WION_TASK_HTTP_PRIVATE_HOSTS", ["connector-demo", "identity-api"], 16);

    public static bool Allows(HttpConnectionDefinition connection) => Allows(connection, out _);

    internal static bool Allows(HttpConnectionDefinition connection, out Uri? tokenEndpoint)
    {
        tokenEndpoint = null;
        if (!Uri.TryCreate(connection.Origin, UriKind.Absolute, out var origin) ||
            !Setting("WION_TASK_HTTP_ORIGINS").Contains(connection.Origin, StringComparer.Ordinal))
        {
            return false;
        }

        if (origin.Scheme != "https" &&
            (ProductionConfiguration.Enabled || Environment.GetEnvironmentVariable("WION_TASK_ALLOW_LOCAL_HTTP") != "true" ||
             !(origin.IsLoopback || origin.Host == "connector-demo")))
        {
            return false;
        }

        if (connection.Authentication.Type != "oauth2-client-credentials")
        {
            return true;
        }

        tokenEndpoint = TokenEndpoint(connection);
        return tokenEndpoint is not null;
    }

    public static Uri? TokenEndpoint(HttpConnectionDefinition connection)
    {
        var auth = connection.Authentication;
        foreach (var entry in Setting("WION_TASK_TOKEN_ROUTES"))
        {
            var route = entry.Split('|', StringSplitOptions.TrimEntries);
            if (route.Length != 4 || route[0] != connection.Origin || route[2] != auth.Audience ||
                auth.Scopes is null || !auth.Scopes.All(route[3].Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains) ||
                !Uri.TryCreate(route[1], UriKind.Absolute, out var uri) || uri.Fragment.Length != 0 ||
                uri.Query.Length != 0 || uri.UserInfo.Length != 0 ||
                uri.Scheme != "https" && (ProductionConfiguration.Enabled ||
                    Environment.GetEnvironmentVariable("WION_TASK_ALLOW_LOCAL_HTTP") != "true" ||
                    uri.Scheme != "http" || !(uri.IsLoopback || uri.Host == "identity-api")))
                continue;
            return uri;
        }
        return null;
    }

    public static byte[] CredentialAad(ProjectScope scope, Guid id, Guid version, long revision, string key) =>
        Encoding.UTF8.GetBytes(FormattableString.Invariant($"http-connection-v1|{scope.OrganizationId:N}|{scope.ProjectId:N}|{id:N}|{version:N}|{revision}|{key}"));

    private static string[] Setting(string name) => (Environment.GetEnvironmentVariable(name) ?? "")
        .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
