using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Domain;

public static class ResourceErrors
{
    public static Error Invalid { get; } = new("request_invalid", "Invalid resource request.", ErrorKind.Validation);

    public static Error Missing { get; } = new("resource_not_found", "Resource not found.", ErrorKind.NotFound);

    public static Error AdminRequired
    {
        get;
    } = new(
        "admin_required",
        "An administrator is required.",
        ErrorKind.Forbidden);

    public static Error CredentialKeyUnavailable
    {
        get;
    } = new(
        "credential_key_unavailable",
        "Credential key unavailable.",
        ErrorKind.Unavailable);

    public static Error HttpOriginDenied { get; } = new("http_origin_denied", "Origin denied.", ErrorKind.Forbidden);

    public static Error DefinitionRejected(string message) =>
        new("definition_rejected", message[..Math.Min(512, message.Length)], ErrorKind.Validation);
}
