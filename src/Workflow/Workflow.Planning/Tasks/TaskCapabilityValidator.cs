using System.Text;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Tasks;

public static class TaskCapabilityValidator
{
    public static TaskKind? CanonicalKind(CapabilityDefinition capability)
    {
        if (capability.TaskSpec is null)
        {
            return capability.Kind switch
            {
                "tool" when capability.Mcp is not null => TaskKind.Mcp,
                "tool" => TaskKind.RegisteredTool,
                "activity" => TaskKind.Custom,
                _ => null
            };
        }

        if (capability.Mcp is not null || capability.Instruction is not null || capability.AgentProfile is not null ||
            capability.ModelVersionId is not null)
        {
            return null;
        }

        var spec = capability.TaskSpec;
        var payloads = (spec.Rule is null ? 0 : 1) + (spec.Http is null ? 0 : 1) +
            (spec.Decision is null ? 0 : 1) + (spec.Projection is null ? 0 : 1);
        if (payloads != 1)
        {
            return null;
        }

        var kind = MatchSpec(capability, spec);
        return kind is not null && Encoding.UTF8.GetByteCount(DefinitionContent.Encode(spec)) <= 16_384
            ? kind : null;
    }

    private static TaskKind? MatchSpec(CapabilityDefinition capability, TaskSpec spec) =>
        spec switch
        {
            { Semantics: TaskSpec.RuleV1, Http: null, Rule: { } rule }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.RuleHandler, ReadOnly: true } &&
                RuleTaskRules.IsValid(rule, capability.InputSchema, capability.OutputSchema) &&
                ValidCopies(rule.CopyFields) && Ordered(rule.OnTrue.Select(v => v.Target)) &&
                Ordered(rule.OnFalse.Select(v => v.Target)) &&
                DefinitionContent.Encode(rule) == DefinitionContent.Encode(CanonicalTaskSpec.Normalize(rule)) => TaskKind.Rule,
            { Semantics: TaskSpec.DecisionV1, Decision: { } decision }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.DecisionHandler, ReadOnly: true } &&
                RuleTaskRules.IsValid(decision, capability.InputSchema, capability.OutputSchema) && ValidCopies(decision.CopyFields) &&
                decision.Rows.All(row => Ordered(row.Values.Select(v => v.Target))) &&
                (decision.Default is null || Ordered(decision.Default.Select(v => v.Target))) &&
                DefinitionContent.Encode(decision) == DefinitionContent.Encode(CanonicalTaskSpec.Normalize(decision)) => TaskKind.Decision,
            { Semantics: TaskSpec.TransformV1, Projection: { } transform }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.TransformHandler, ReadOnly: true } &&
                ValidProjection(capability, transform, validation: false) => TaskKind.Transform,
            { Semantics: TaskSpec.ValidationV1, Projection: { } validation }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.ValidationHandler, ReadOnly: true } &&
                ValidProjection(capability, validation, validation: true) => TaskKind.Validation,
            { Semantics: TaskSpec.HttpV1, Rule: null, Http: { } http }
                when capability is { Kind: "tool", HandlerKey: TaskSpec.HttpHandler } &&
                http.ConnectionVersionId != Guid.Empty && http.OperationVersionId != Guid.Empty &&
                DefinitionRules.ValidDigest(http.OperationDigest) &&
                ValidCopies(http.PathParameters) && ValidCopies(http.QueryParameters) && ValidCopies(http.BodyFields) &&
                http.PathParameters.Concat(http.QueryParameters).All(p => HttpConnectionRules.ValidParameter(p.Target)) &&
                http.PathParameters.Concat(http.QueryParameters).Concat(http.BodyFields).All(p =>
                    BoundedObjectSchema.FieldType(capability.InputSchema, p.Field, true) is not null) => TaskKind.Http,
            _ => null
        };

    private static bool ValidProjection(CapabilityDefinition capability, ProjectionTaskSpec projection, bool validation) =>
        RuleTaskRules.IsValid(projection, capability.InputSchema, capability.OutputSchema, validation) &&
        ValidCopies(projection.CopyFields) && Ordered(projection.Literals.Select(v => v.Target)) &&
        DefinitionContent.Encode(projection) == DefinitionContent.Encode(CanonicalTaskSpec.Normalize(projection));

    private static bool ValidCopies(TaskFieldCopy[]? copies) => copies is { Length: <= 32 } &&
        copies.All(copy => copy is { Target.Length: >= 1 and <= 64, Field.Length: >= 1 and <= 64 }) &&
        Ordered(copies.Select(copy => copy.Target));

    private static bool Ordered(IEnumerable<string> values)
    {
        string? before = null;
        foreach (var value in values)
        {
            if (before is not null && StringComparer.Ordinal.Compare(before, value) >= 0)
            {
                return false;
            }

            before = value;
        }
        return true;
    }
}
