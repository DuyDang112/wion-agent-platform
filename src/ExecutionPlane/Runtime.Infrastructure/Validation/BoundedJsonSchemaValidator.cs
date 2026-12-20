using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Validate the explicitly supported, bounded closed-object JSON Schema subset.</summary>
public sealed class BoundedJsonSchemaValidator : IJsonSchemaValidator
{
    public Result<Unit> Validate(string json, string schemaJson) =>
        JsonPayload.IsValid(json) && BoundedObjectSchema.Validate(json, schemaJson)
            ? Result<Unit>.Success(default)
            : RuntimeErrors.Fail<Unit>("schema_rejected");
}
