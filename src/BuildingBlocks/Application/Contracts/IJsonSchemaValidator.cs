using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Schema validation boundary.</summary>
public interface IJsonSchemaValidator
{
    /// <summary>Validate against pinned schema with bounded resources; reject external schema fetch by default.</summary>
    Result<Unit> Validate(string json, string schemaJson);
}
