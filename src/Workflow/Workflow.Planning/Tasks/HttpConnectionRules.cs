using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Tasks;

public static class HttpConnectionRules
{
    public static Uri Validate(HttpConnectionDefinition connection)
    {
        if (connection.ApiVersion != HttpConnectionDefinition.Version1 || connection.Kind != "http" ||
            !DefinitionRules.ValidKey(connection.Name) || connection.Version < 1 ||
            !Uri.TryCreate(connection.Origin, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.Host.Length == 0 || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            connection.Origin != uri.GetLeftPart(UriPartial.Authority) ||
            connection.Authentication is null || connection.Operations is not { Length: <= 32 })
            throw new DefinitionException("Invalid HTTP connection definition.");

        var auth = connection.Authentication;
        var valid = auth.Type switch
        {
            "none" => auth.CredentialRef is null && auth.Audience is null && auth.Scopes is null,
            "bearer" => DefinitionRules.ValidKey(auth.CredentialRef) && auth.Audience is null && auth.Scopes is null,
            "oauth2-client-credentials" => DefinitionRules.ValidKey(auth.CredentialRef) &&
                auth.Audience is { Length: >= 1 and <= 256 } && auth.Audience.All(IsVisible) &&
                auth.Scopes is { Length: >= 1 and <= 16 } && auth.Scopes.All(scope =>
                    scope is { Length: >= 1 and <= 128 } && scope.All(IsVisible)) &&
                auth.Scopes.Distinct(StringComparer.Ordinal).Count() == auth.Scopes.Length,
            _ => false
        };
        if (!valid) throw new DefinitionException("Unsupported HTTP connection authentication.");
        var operations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var operation in connection.Operations)
        {
            ValidateOperation(operation);
            if (!operations.Add(operation.Reference)) throw new DefinitionException("Duplicate HTTP operation version.");
        }
        return uri;
    }

    public static void ValidateOperation(HttpOperationDefinition? operation)
    {
        if (operation is null || !DefinitionRules.ValidKey(operation.Name) || operation.Version < 1 ||
            operation.Method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE") ||
            operation.ReadOnly is null || operation.TimeoutSeconds is < 1 or > 40 ||
            operation.ReadOnly.Value && operation.IdempotencyProfile is not null ||
            !operation.ReadOnly.Value && operation.IdempotencyProfile != "action-key-v1" ||
            !BoundedObjectSchema.IsSupported(operation.InputSchema) || !BoundedObjectSchema.IsSupported(operation.OutputSchema) ||
            operation.BodySchema is not null && (operation.Method == "GET" || !BoundedObjectSchema.IsSupported(operation.BodySchema)) ||
            operation.RequiredPathParameters is not { Length: <= 16 } || operation.QueryParameters is not { Length: <= 16 } ||
            operation.RequiredPathParameters.Concat(operation.QueryParameters).Any(name => !ValidParameter(name)) ||
            operation.RequiredPathParameters.Concat(operation.QueryParameters).Distinct(StringComparer.Ordinal).Count() !=
                operation.RequiredPathParameters.Length + operation.QueryParameters.Length ||
            operation.RequiredPathParameters.Any(name => BoundedObjectSchema.FieldType(operation.InputSchema, name, true) is null) ||
            operation.QueryParameters.Any(name => BoundedObjectSchema.FieldType(operation.InputSchema, name, false) is null))
            throw new DefinitionException("Invalid HTTP operation definition.");

        var template = operation.PathTemplate;
        if (template is not { Length: >= 1 and <= 512 } || template[0] != '/')
            throw new DefinitionException("Invalid HTTP path template.");
        var variables = new HashSet<string>(StringComparer.Ordinal);
        foreach (var segment in template[1..].Split('/'))
        {
            if (segment.StartsWith('{') && segment.EndsWith('}') && segment.Length > 2)
            {
                if (!ValidParameter(segment[1..^1]) || !variables.Add(segment[1..^1]))
                    throw new DefinitionException("Invalid HTTP path parameter.");
            }
            else if ((segment.Length == 0 && template != "/") || segment is "." or ".." ||
                segment.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.' or '_' or '~')))
                throw new DefinitionException("Invalid HTTP path segment.");
        }
        if (!variables.SetEquals(operation.RequiredPathParameters))
            throw new DefinitionException("HTTP path parameters do not match the approved template.");
    }

    internal static bool ValidParameter(string? name) => name is { Length: >= 1 and <= 64 } &&
        char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static bool IsVisible(char c) => c is >= '!' and <= '~';
}
