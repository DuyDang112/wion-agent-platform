using WionAgent.ControlPlane.Api.Security;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Serialization;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

internal static class AuthoringEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var workflows = v1.MapGroup("/workflows").WithTags("Workflow authoring");
        workflows.MapPost("/validate", (AuthoringRequest request, PublishWorkflow handler, HttpContext http, CancellationToken ct) =>
            handler.ExecuteAsync(request, false, Access.Actor(http.User), ct)).RequireAuthorization(Access.Edit)
            .Produces<CompilationPreview>().ProducesProblem(422);
        workflows.MapPost("/publish", (AuthoringRequest request, PublishWorkflow handler, HttpContext http, CancellationToken ct) =>
            handler.ExecuteAsync(request, true, Access.Actor(http.User), ct)).RequireAuthorization(Access.Publish)
            .Produces<PublicationResult>().ProducesProblem(422).ProducesProblem(409);
        workflows.MapPost("/import-yaml", (YamlImportRequest request) =>
        {
            if (request.WorkflowYaml is not { Length: > 0 and <= 65536 } ||
                request.AgentYaml is not { Length: <= 8 } || request.Provider is not ("mock" or "openai" or "anthropic" or "local") ||
                request.AgentYaml.Any(a => a is not { Length: > 0 and <= 65536 })) return ApiResults.Invalid();
            try
            {
                var result = new AuthoringRequest
                {
                    Workflow = YamlDefinitionReader.ReadWorkflow(request.WorkflowYaml),
                    Agents = request.AgentYaml.Select(YamlDefinitionReader.ReadCapability).ToArray(),
                    Provider = request.Provider,
                    TaskVersions = request.TaskVersions
                };
                if (result.Agents.Any(a => a.Kind != "agent")) return ApiResults.Invalid();
                return Results.Ok(result);
            }
            catch (Exception e) when (e is DefinitionException or YamlDotNet.Core.YamlException or InvalidDataException)
            { return ApiResults.Error("yaml_rejected", 422); }
        }).RequireAuthorization(Access.Edit).Produces<AuthoringRequest>().ProducesProblem(422);
    }
}
