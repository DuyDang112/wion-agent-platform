using System.Text;
using WionAgent.ControlPlane.Api.Security;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;
using YamlDotNet.Core;

namespace WionAgent.ControlPlane.Api;

internal static class TaskRegistryEndpoints
{
    public static void Map(RouteGroupBuilder project)
    {
        var routes = project.MapGroup("/tasks").WithTags("Declarative tasks");
        routes.MapGet("", (TaskRegistryQueries queries, CancellationToken ct, int limit = 50, int offset = 0) =>
            queries.ListAsync(null, limit, offset, ct)).RequireAuthorization(Access.Read).Produces<TaskVersionInfo[]>();
        routes.MapGet("/{id:guid}/versions", (Guid id, TaskRegistryQueries queries, CancellationToken ct,
            int limit = 50, int offset = 0) => queries.ListAsync(id, limit, offset, ct)).RequireAuthorization(Access.Read)
            .Produces<TaskVersionInfo[]>();
        routes.MapPost("/validate", (TaskDefinition request, TaskRegistryCommands service, CancellationToken ct) =>
            service.ValidateAsync(request, ct)).RequireAuthorization(Access.Edit).Produces<TaskPublication>().Produces(422);
        routes.MapPost("/import-yaml", (TaskYamlImport request) =>
        {
            if (request.TaskYaml is not { Length: > 0 and <= 16_384 }) return ApiResults.Invalid();
            try { return Results.Ok(YamlDefinitionReader.ReadTask(request.TaskYaml)); }
            catch (Exception error) when (error is YamlException or InvalidDataException or EncoderFallbackException)
            { return ApiResults.Error("yaml_rejected", 422); }
        }).RequireAuthorization(Access.Edit).Produces<TaskDefinition>().Produces(422);
        routes.MapPost("/drafts", (SaveTaskDraft request, TaskRegistryCommands service, HttpContext http, CancellationToken ct) =>
            service.SaveAsync(request, Access.Actor(http.User), ct)).RequireAuthorization(Access.Edit)
            .Produces(200).Produces(201).Produces(409).Produces(422);
        routes.MapPost("/{id:guid}/publish", (Guid id, RevisionRequest request, TaskRegistryCommands service,
            HttpContext http, CancellationToken ct) => service.PublishAsync(id, request.ExpectedRevision, Access.Actor(http.User), ct))
            .RequireAuthorization(Access.Publish).Produces<TaskPublication>().Produces(403).Produces(409).Produces(422);
        routes.MapPut("/versions/{id:guid}/permission", (Guid id, SetTaskPermission request, TaskRegistryCommands service,
            HttpContext http, CancellationToken ct) => service.SetPermissionAsync(id, request, Access.Actor(http.User), ct))
            .RequireAuthorization("project-admin").Produces(200).Produces(403).Produces(409);
    }
}
