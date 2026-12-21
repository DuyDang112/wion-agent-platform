using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Api.Security;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;
using System.Text;

namespace WionAgent.ControlPlane.Api;

internal static class ConnectionEndpoints
{
    public static void Map(RouteGroupBuilder project)
    {
        var routes = project.MapGroup("/connections").WithTags("HTTP connections");
        routes.MapGet("", async (ControlDatabase db, CancellationToken ct) =>
            await db.ReadAsync((read, token) => read.Scoped<HttpConnectionRow>().OrderBy(row => row.Name)
                .Take(100).Select(row => new HttpConnectionSummary(row.Id, row.Name, row.Enabled,
                    row.Revision, row.CredentialVersion != null)).ToArrayAsync(token), ct))
            .RequireAuthorization(Access.Read);
        routes.MapPost("", (HttpConnectionDefinition definition, ConnectionCommands service, HttpContext http, CancellationToken ct) =>
            service.PublishConnectionAsync(definition, Access.Actor(http.User), ct)).RequireAuthorization("project-admin");
        routes.MapPost("/import-yaml", (HttpConnectionYamlImport request) =>
        {
            if (request.ConnectionYaml is not { Length: > 0 and <= 16_384 }) return ApiResults.Invalid();
            try { return Results.Ok(YamlDefinitionReader.ReadHttpConnection(request.ConnectionYaml)); }
            catch (Exception error) when (error is YamlDotNet.Core.YamlException or InvalidDataException or EncoderFallbackException)
            { return ApiResults.Error("yaml_rejected", 422); }
        }).RequireAuthorization("project-admin");
        routes.MapPost("/{id:guid}/operations/publish", (Guid id, PublishHttpOperation request, ConnectionCommands service,
            HttpContext http, CancellationToken ct) => service.PublishOperationAsync(id, request, Access.Actor(http.User), ct))
            .RequireAuthorization("project-admin");
        routes.MapPut("/{id:guid}/state", (Guid id, SetHttpConnectionState request, ConnectionCommands service,
            HttpContext http, CancellationToken ct) => service.ChangeStateAsync(id, request, Access.Actor(http.User), ct))
            .RequireAuthorization("project-admin");
        routes.MapPut("/{id:guid}/credential", (Guid id, RotateHttpCredential request, ConnectionCommands service,
            HttpContext http, CancellationToken ct) => service.RotateCredentialAsync(id, request, Access.Actor(http.User), ct))
            .RequireAuthorization("project-admin");
    }
}

internal sealed class HttpConnectionRow : ScopedRow
{
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public bool Enabled { get; init; }
    public long Revision { get; init; }
    public Guid? CredentialVersion { get; init; }
}
