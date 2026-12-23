using System.Text.Json;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Tasks;

/// <summary>Builds the canonical capability from a definition and dependencies resolved by the caller.</summary>
public static class TaskDefinitionCompiler
{
    public static CapabilityDefinition Normalize(
        TaskDefinition document,
        BoundHttpOperation? approvedOperation = null,
        CapabilityDefinition? registeredMcp = null)
    {
        if (document.ApiVersion != TaskDefinition.Version1 || !DefinitionRules.ValidKey(document.Name) ||
            document.Version < 1 || document.Spec is null || document.AgentExposure?.Enabled == true ||
            !BoundedObjectSchema.IsSupported(document.InputSchema) || !BoundedObjectSchema.IsSupported(document.OutputSchema))
        {
            throw new DefinitionException("Invalid task envelope or unsupported agent exposure.");
        }

        var source = document.Spec;
        var hasHttp = source.ConnectionRef is not null || source.OperationRef is not null ||
            source.PathParameters is not null || source.QueryParameters is not null || source.BodyFields is not null;
        var hasRule = source.Expression is not null || source.CopyFields is not null ||
            source.OnTrue is not null || source.OnFalse is not null;
        var hasDecision = source.HitPolicy is not null || source.Rows is not null || source.Default is not null ||
            source.FailOnNoMatch is not null;
        var hasProjection = source.Literals is not null;
        var local = approvedOperation is null && registeredMcp is null && source.ToolRef is null;

        var capability = document.Kind switch
        {
            "mcp" when !hasHttp && !hasRule && !hasDecision && !hasProjection && approvedOperation is null &&
                registeredMcp is { Mcp: not null, ReadOnly: true } && McpToolBinding.IsHandler(registeredMcp.HandlerKey) &&
                registeredMcp.Reference == source.ToolRef && document.Reference == registeredMcp.Reference &&
                document.InputSchema == registeredMcp.InputSchema && document.OutputSchema == registeredMcp.OutputSchema => registeredMcp,
            "rule" when local && !hasHttp && !hasDecision && !hasProjection &&
                source.Expression is not null && source.OnTrue is not null && source.OnFalse is not null => CompileRule(document),
            "decision" or "transform" or "validation" when local && !hasHttp &&
                source.Expression is null && source.OnTrue is null && source.OnFalse is null =>
                CompilePureProgram(document, hasDecision, hasProjection),
            "http" when !hasRule && !hasDecision && !hasProjection && source.ToolRef is null && registeredMcp is null &&
                approvedOperation is { ConnectionVersionId: var connection, Operation: { } operation } && connection != Guid.Empty &&
                DefinitionRules.ValidReference(source.ConnectionRef) && source.ConnectionRef == approvedOperation.ConnectionRef &&
                DefinitionRules.ValidReference(source.OperationRef) && source.OperationRef == operation.Reference =>
                CompileHttp(document, approvedOperation),
            _ => throw new DefinitionException("Invalid, mismatched or unresolved task specification.")
        };

        DefinitionRules.ValidateCapability(capability);
        return capability;
    }

    private static CapabilityDefinition CompileRule(TaskDefinition document)
    {
        var source = document.Spec;
        var rule = new RuleTaskSpec(source.Expression!, Map(source.CopyFields), Literals(source.OnTrue!), Literals(source.OnFalse!));
        if (!RuleTaskRules.IsValid(rule, document.InputSchema, document.OutputSchema))
        {
            throw new DefinitionException("Invalid rule expression or output binding.");
        }

        return Envelope(document) with
        {
            Kind = "activity",
            HandlerKey = TaskSpec.RuleHandler,
            TaskSpec = new(TaskSpec.RuleV1) { Rule = CanonicalTaskSpec.Normalize(rule) }
        };
    }

    private static CapabilityDefinition CompilePureProgram(TaskDefinition document, bool hasDecision, bool hasProjection)
    {
        var source = document.Spec;
        var copies = Map(source.CopyFields);
        if (document.Kind == "decision" && !hasProjection && source.HitPolicy == "FIRST" &&
            source.Rows is { Length: >= 1 and <= 32 } && source.Rows.All(row => row?.Values is not null))
        {
            var decision = new DecisionTaskSpec(
                copies,
                source.Rows.Select(row => new TaskDecisionRow(row.Expression, Literals(row.Values))).ToArray(),
                source.Default is null ? null : Literals(source.Default),
                source.FailOnNoMatch == true);
            if (RuleTaskRules.IsValid(decision, document.InputSchema, document.OutputSchema))
            {
                return Envelope(document) with
                {
                    Kind = "activity",
                    HandlerKey = TaskSpec.DecisionHandler,
                    TaskSpec = new(TaskSpec.DecisionV1) { Decision = CanonicalTaskSpec.Normalize(decision) }
                };
            }
        }

        if (document.Kind is "validation" or "transform" && !hasDecision)
        {
            bool validation = document.Kind == "validation";
            var projection = new ProjectionTaskSpec(copies, source.Literals is null ? [] : Literals(source.Literals));
            if (RuleTaskRules.IsValid(projection, document.InputSchema, document.OutputSchema, validation))
            {
                return Envelope(document) with
                {
                    Kind = "activity",
                    HandlerKey = validation ? TaskSpec.ValidationHandler : TaskSpec.TransformHandler,
                    TaskSpec = new(validation ? TaskSpec.ValidationV1 : TaskSpec.TransformV1)
                    {
                        Projection = CanonicalTaskSpec.Normalize(projection)
                    }
                };
            }
        }

        throw new DefinitionException("Invalid deterministic task program or output binding.");
    }

    private static CapabilityDefinition CompileHttp(TaskDefinition document, BoundHttpOperation approvedOperation)
    {
        var operation = approvedOperation.Operation;
        HttpConnectionRules.ValidateOperation(operation);

        var source = document.Spec;
        var path = Map(source.PathParameters);
        var query = Map(source.QueryParameters);
        var body = Map(source.BodyFields);
        var bindings = path.Concat(query).Concat(body).ToArray();
        if (!operation.RequiredPathParameters.ToHashSet(StringComparer.Ordinal).SetEquals(path.Select(p => p.Target)) ||
            query.Any(p => !operation.QueryParameters.Contains(p.Target, StringComparer.Ordinal)) ||
            operation.BodySchema is null && body.Length > 0 ||
            operation.BodySchema is { } bodySchema &&
                (!body.All(p => BoundedObjectSchema.CanMapField(document.InputSchema, p.Field, bodySchema, p.Target)) ||
                 !BoundedObjectSchema.CoversRequired(bodySchema, body.Select(p => p.Target))) ||
            !bindings.All(p => BoundedObjectSchema.CanMapField(document.InputSchema, p.Field, operation.InputSchema, p.Target)) ||
            !BoundedObjectSchema.CoversRequired(operation.InputSchema, bindings.Select(p => p.Target)) ||
            !BoundedObjectSchema.CanBind(operation.OutputSchema, document.OutputSchema))
        {
            throw new DefinitionException("Task mapping is incompatible with the approved HTTP operation.");
        }

        var pin = approvedOperation.Pin();
        return Envelope(document) with
        {
            Kind = "tool",
            ReadOnly = operation.ReadOnly!.Value,
            HandlerKey = TaskSpec.HttpHandler,
            TaskSpec = new(TaskSpec.HttpV1)
            {
                Http = new(approvedOperation.ConnectionVersionId, pin.Id, pin.Digest, path, query, body)
            }
        };
    }

    private static CapabilityDefinition Envelope(TaskDefinition document) => new()
    {
        Name = document.Name,
        Version = document.Version,
        InputSchema = document.InputSchema,
        OutputSchema = document.OutputSchema
    };

    private static TaskFieldCopy[] Map(Dictionary<string, string>? map) => map is null ? [] :
        map.OrderBy(field => field.Key, StringComparer.Ordinal)
            .Select(field => new TaskFieldCopy(field.Key, field.Value))
            .ToArray();

    private static TaskLiteral[] Literals(Dictionary<string, JsonElement> values) =>
        values.OrderBy(field => field.Key, StringComparer.Ordinal)
            .Select(field => new TaskLiteral(field.Key, field.Value))
            .ToArray();
}
