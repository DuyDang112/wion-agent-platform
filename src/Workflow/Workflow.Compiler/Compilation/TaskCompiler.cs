using System.Globalization;
using System.Text;
using System.Text.Json;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Compiler;

public static class TaskCompiler
{
    public static CapabilityDefinition Normalize(TaskDefinition document, BoundHttpOperation? approvedOperation = null,
        CapabilityDefinition? registeredMcp = null)
    {
        if (document.ApiVersion != TaskDefinition.Version1 || !DefinitionRules.ValidKey(document.Name) ||
            document.Version < 1 || document.Spec is null || document.AgentExposure?.Enabled == true ||
            !BoundedObjectSchema.IsSupported(document.InputSchema) || !BoundedObjectSchema.IsSupported(document.OutputSchema))
            throw new DefinitionException("Invalid task envelope or unsupported agent exposure.");

        var source = document.Spec;
        var hasHttp = source.ConnectionRef is not null || source.OperationRef is not null ||
            source.PathParameters is not null || source.QueryParameters is not null || source.BodyFields is not null;
        var hasRule = source.Expression is not null || source.CopyFields is not null || source.OnTrue is not null || source.OnFalse is not null;
        var hasDecision = source.HitPolicy is not null || source.Rows is not null || source.Default is not null || source.FailOnNoMatch is not null;
        var hasProjection = source.Literals is not null;
        if (document.Kind == "mcp" && !hasHttp && !hasRule && !hasDecision && !hasProjection && registeredMcp is { Mcp: not null, ReadOnly: true } &&
            McpToolBinding.IsHandler(registeredMcp.HandlerKey) && registeredMcp.Reference == source.ToolRef &&
            document.Reference == registeredMcp.Reference && document.InputSchema == registeredMcp.InputSchema &&
            document.OutputSchema == registeredMcp.OutputSchema && approvedOperation is null)
        {
            DefinitionRules.ValidateCapability(registeredMcp);
            return registeredMcp;
        }

        CapabilityDefinition capability = new()
        {
            Name = document.Name,
            Version = document.Version,
            InputSchema = document.InputSchema,
            OutputSchema = document.OutputSchema
        };
        if (document.Kind == "rule" && !hasHttp && !hasDecision && !hasProjection && source.ToolRef is null &&
            approvedOperation is null && registeredMcp is null && source.Expression is not null &&
            source.OnTrue is not null && source.OnFalse is not null)
        {
            var rule = new RuleTaskSpec(source.Expression, Map(source.CopyFields),
                Literals(source.OnTrue), Literals(source.OnFalse));
            if (!RuleTaskRules.IsValid(rule, document.InputSchema, document.OutputSchema))
                throw new DefinitionException("Invalid rule expression or output binding.");
            capability = capability with
            {
                Kind = "activity",
                HandlerKey = TaskSpec.RuleHandler,
                TaskSpec = new(TaskSpec.RuleV1) { Rule = NormalizeRule(rule) }
            };
        }
        else if (document.Kind is "decision" or "transform" or "validation" &&
            !hasHttp && source.ToolRef is null && approvedOperation is null && registeredMcp is null &&
            source.Expression is null && source.OnTrue is null && source.OnFalse is null)
        {
            capability = CompilePureProgram(document, capability, hasDecision, hasProjection);
        }
        else if (document.Kind == "http" && !hasRule && !hasDecision && !hasProjection && source.ToolRef is null && registeredMcp is null &&
            approvedOperation is { ConnectionVersionId: var connection, Operation: { } operation } && connection != Guid.Empty &&
            ValidReference(source.ConnectionRef) && source.ConnectionRef == approvedOperation.ConnectionRef &&
            ValidReference(source.OperationRef) && source.OperationRef == operation.Reference)
        {
            HttpConnectionRules.ValidateOperation(operation);
            var path = Map(source.PathParameters);
            var query = Map(source.QueryParameters);
            var body = Map(source.BodyFields);
            if (!operation.RequiredPathParameters.ToHashSet(StringComparer.Ordinal).SetEquals(path.Select(p => p.Target)) ||
                query.Any(p => !operation.QueryParameters.Contains(p.Target, StringComparer.Ordinal)) ||
                operation.BodySchema is null && body.Length > 0 ||
                operation.BodySchema is { } bodySchema &&
                    (!body.All(p => BoundedObjectSchema.CanMapField(document.InputSchema, p.Field, bodySchema, p.Target)) ||
                     !BoundedObjectSchema.CoversRequired(bodySchema, body.Select(p => p.Target))) ||
                !path.Concat(query).Concat(body).All(p => BoundedObjectSchema.CanMapField(document.InputSchema,
                    p.Field, operation.InputSchema, p.Target)) ||
                !BoundedObjectSchema.CoversRequired(operation.InputSchema, path.Concat(query).Concat(body).Select(p => p.Target)) ||
                !BoundedObjectSchema.CanBind(operation.OutputSchema, document.OutputSchema))
                throw new DefinitionException("Task mapping is incompatible with the approved HTTP operation.");

            var pin = approvedOperation.Pin();
            capability = capability with
            {
                Kind = "tool",
                ReadOnly = operation.ReadOnly!.Value,
                HandlerKey = TaskSpec.HttpHandler,
                TaskSpec = new(TaskSpec.HttpV1) { Http = new(connection, pin.Id, pin.Digest, path, query, body) }
            };
        }
        else throw new DefinitionException("Invalid, mismatched or unresolved task specification.");
        DefinitionRules.ValidateCapability(capability);
        return capability;
    }

    public static bool ValidReference(string? reference)
    {
        if (reference is null) return false;
        var at = reference.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && DefinitionRules.ValidKey(reference[..at]) &&
            int.TryParse(reference.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int version) &&
            version > 0 && reference.AsSpan(at + 1).SequenceEqual(version.ToString(CultureInfo.InvariantCulture));
    }

    public static TaskKind? CanonicalKind(CapabilityDefinition capability)
    {
        if (capability.TaskSpec is null)
            return capability is { Kind: "tool", ReadOnly: true, Mcp: not null } &&
                McpToolBinding.IsHandler(capability.HandlerKey) ? TaskKind.Mcp : null;

        if (capability.Mcp is not null || capability.Instruction is not null || capability.AgentProfile is not null ||
            capability.ModelVersionId is not null)
            return null;
        var spec = capability.TaskSpec;
        var payloads = (spec.Rule is null ? 0 : 1) + (spec.Http is null ? 0 : 1) +
            (spec.Decision is null ? 0 : 1) + (spec.Projection is null ? 0 : 1);
        if (payloads != 1) return null;

        TaskKind? kind = spec switch
        {
            { Semantics: TaskSpec.RuleV1, Http: null, Rule: { } rule }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.RuleHandler, ReadOnly: true } &&
                RuleTaskRules.IsValid(rule, capability.InputSchema, capability.OutputSchema) &&
                ValidCopies(rule.CopyFields) && Ordered(rule.OnTrue.Select(v => v.Target)) &&
                Ordered(rule.OnFalse.Select(v => v.Target)) &&
                DefinitionContent.Encode(rule) == DefinitionContent.Encode(NormalizeRule(rule)) => TaskKind.Rule,
            { Semantics: TaskSpec.DecisionV1, Decision: { } decision }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.DecisionHandler, ReadOnly: true } &&
                RuleTaskRules.IsValid(decision, capability.InputSchema, capability.OutputSchema) && ValidCopies(decision.CopyFields) &&
                decision.Rows.All(row => Ordered(row.Values.Select(v => v.Target))) &&
                (decision.Default is null || Ordered(decision.Default.Select(v => v.Target))) &&
                DefinitionContent.Encode(decision) == DefinitionContent.Encode(NormalizeDecision(decision)) => TaskKind.Decision,
            { Semantics: TaskSpec.TransformV1, Projection: { } transform }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.TransformHandler, ReadOnly: true } &&
                ValidProjection(capability, transform, validation: false) => TaskKind.Transform,
            { Semantics: TaskSpec.ValidationV1, Projection: { } validation }
                when capability is { Kind: "activity", HandlerKey: TaskSpec.ValidationHandler, ReadOnly: true } &&
                ValidProjection(capability, validation, validation: true) => TaskKind.Validation,
            { Semantics: TaskSpec.HttpV1, Rule: null, Http: { } http }
                when capability is { Kind: "tool", HandlerKey: TaskSpec.HttpHandler } &&
                http.ConnectionVersionId != Guid.Empty && http.OperationVersionId != Guid.Empty &&
                http.OperationDigest is { Length: 64 } && http.OperationDigest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') &&
                ValidCopies(http.PathParameters) && ValidCopies(http.QueryParameters) && ValidCopies(http.BodyFields) &&
                http.PathParameters.Concat(http.QueryParameters).All(p => HttpConnectionRules.ValidParameter(p.Target)) &&
                http.PathParameters.Concat(http.QueryParameters).Concat(http.BodyFields).All(p =>
                    BoundedObjectSchema.FieldType(capability.InputSchema, p.Field, true) is not null) => TaskKind.Http,
            _ => null
        };
        return kind is not null && Encoding.UTF8.GetByteCount(DefinitionContent.Encode(capability.TaskSpec)) <= 16_384
            ? kind : null;
    }

    private static CapabilityDefinition CompilePureProgram(TaskDefinition document, CapabilityDefinition capability,
        bool hasDecision, bool hasProjection)
    {
        var source = document.Spec;
        var copies = Map(source.CopyFields);
        if (document.Kind == "decision" && !hasProjection && source.HitPolicy == "FIRST" &&
            source.Rows is { Length: >= 1 and <= 32 } && source.Rows.All(row => row?.Values is not null))
        {
            var decision = new DecisionTaskSpec(copies,
                source.Rows.Select(row => new TaskDecisionRow(row.Expression, Literals(row.Values))).ToArray(),
                source.Default is null ? null : Literals(source.Default), source.FailOnNoMatch == true);
            if (RuleTaskRules.IsValid(decision, document.InputSchema, document.OutputSchema))
                return capability with { Kind = "activity", HandlerKey = TaskSpec.DecisionHandler,
                    TaskSpec = new(TaskSpec.DecisionV1) { Decision = NormalizeDecision(decision) } };
        }
        if (document.Kind is "validation" or "transform" && !hasDecision)
        {
            bool validation = document.Kind == "validation";
            var projection = new ProjectionTaskSpec(copies, source.Literals is null ? [] : Literals(source.Literals));
            if (RuleTaskRules.IsValid(projection, document.InputSchema, document.OutputSchema, validation))
                return capability with { Kind = "activity",
                    HandlerKey = validation ? TaskSpec.ValidationHandler : TaskSpec.TransformHandler,
                    TaskSpec = new(validation ? TaskSpec.ValidationV1 : TaskSpec.TransformV1)
                    { Projection = NormalizeProjection(projection) } };
        }
        throw new DefinitionException("Invalid deterministic task program or output binding.");
    }

    private static bool ValidProjection(CapabilityDefinition capability, ProjectionTaskSpec projection, bool validation) =>
        RuleTaskRules.IsValid(projection, capability.InputSchema, capability.OutputSchema, validation) &&
        ValidCopies(projection.CopyFields) && Ordered(projection.Literals.Select(v => v.Target)) &&
        DefinitionContent.Encode(projection) == DefinitionContent.Encode(NormalizeProjection(projection));

    private static TaskFieldCopy[] Map(Dictionary<string, string>? map) => map is null ? [] :
        map.OrderBy(field => field.Key, StringComparer.Ordinal).Select(field => new TaskFieldCopy(field.Key, field.Value)).ToArray();

    private static TaskLiteral[] Literals(Dictionary<string, JsonElement> values) =>
        values.OrderBy(field => field.Key, StringComparer.Ordinal).Select(field => new TaskLiteral(field.Key, field.Value)).ToArray();

    private static RuleTaskSpec NormalizeRule(RuleTaskSpec rule) => rule with
    {
        Expression = NormalizeExpression(rule.Expression),
        OnTrue = rule.OnTrue.Select(NormalizeLiteral).ToArray(),
        OnFalse = rule.OnFalse.Select(NormalizeLiteral).ToArray()
    };

    private static TaskExpression NormalizeExpression(TaskExpression expression) => expression with
    {
        Value = NormalizeValue(expression.Value),
        All = expression.All?.Select(NormalizeExpression).ToArray(),
        Any = expression.Any?.Select(NormalizeExpression).ToArray(),
        Not = expression.Not is { } operand ? NormalizeExpression(operand) : null
    };

    private static TaskLiteral NormalizeLiteral(TaskLiteral literal) => literal with { Value = NormalizeValue(literal.Value) };

    private static ProjectionTaskSpec NormalizeProjection(ProjectionTaskSpec projection) =>
        projection with { Literals = projection.Literals.Select(NormalizeLiteral).ToArray() };

    private static DecisionTaskSpec NormalizeDecision(DecisionTaskSpec decision) => decision with
    {
        Rows = decision.Rows.Select(row => new TaskDecisionRow(NormalizeExpression(row.Expression),
            row.Values.Select(NormalizeLiteral).ToArray())).ToArray(),
        Default = decision.Default?.Select(NormalizeLiteral).ToArray()
    };

    private static JsonElement NormalizeValue(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number) return value;
        var text = value.GetDecimal().ToString("G29", CultureInfo.InvariantCulture);
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static bool ValidCopies(TaskFieldCopy[]? copies) => copies is { Length: <= 32 } &&
        copies.All(copy => copy is { Target.Length: >= 1 and <= 64, Field.Length: >= 1 and <= 64 }) &&
        Ordered(copies.Select(copy => copy.Target));

    private static bool Ordered(IEnumerable<string> values)
    {
        string? before = null;
        foreach (var value in values)
        {
            if (before is not null && StringComparer.Ordinal.Compare(before, value) >= 0) return false;
            before = value;
        }
        return true;
    }
}
