using System.Text.Json;

namespace WionAgent.Workflow.Definitions;

public static class RuleTaskRules
{
    public static bool IsValid(RuleTaskSpec rule, string inputSchema, string outputSchema)
    {
        int visited = 0;
        return ValidExpression(rule.Expression, inputSchema, 1, ref visited) &&
            ValidCopies(rule.CopyFields, inputSchema, outputSchema) &&
            ValidOutput(rule.CopyFields, rule.OnTrue, outputSchema) &&
            ValidOutput(rule.CopyFields, rule.OnFalse, outputSchema);
    }

    public static bool IsValid(DecisionTaskSpec decision, string inputSchema, string outputSchema)
    {
        if (decision.Rows is not { Length: >= 1 and <= 32 } ||
            !ValidCopies(decision.CopyFields, inputSchema, outputSchema) ||
            decision.FailOnNoMatch == (decision.Default is not null) ||
            decision.Default is { } fallback && !ValidOutput(decision.CopyFields, fallback, outputSchema)) return false;

        int visited = 0;
        foreach (var row in decision.Rows)
            if (row is null || !ValidExpression(row.Expression, inputSchema, 1, ref visited) ||
                !ValidOutput(decision.CopyFields, row.Values, outputSchema)) return false;
        return true;
    }

    public static bool IsValid(ProjectionTaskSpec projection, string inputSchema, string outputSchema, bool validation) =>
        ValidCopies(projection.CopyFields, inputSchema, outputSchema) &&
        ValidOutput(projection.CopyFields, projection.Literals, outputSchema) &&
        (!validation || projection.Literals.Any(value => value.Target == "valid" && value.Value.ValueKind == JsonValueKind.True));

    private static bool ValidCopies(TaskFieldCopy[]? fields, string inputSchema, string outputSchema) =>
        fields is { Length: <= 32 } && fields.All(copy => copy is not null &&
            copy.Target is { Length: >= 1 and <= 64 } && copy.Field is { Length: >= 1 and <= 64 } &&
            BoundedObjectSchema.CanMapField(inputSchema, copy.Field, outputSchema, copy.Target));

    private static bool ValidExpression(TaskExpression? expression, string schema, int depth, ref int visited)
    {
        if (expression is null || depth > 8 || ++visited > 64) return false;
        var hasPredicate = expression.Field is not null || expression.Operator is not null ||
            expression.Value.ValueKind != JsonValueKind.Undefined;
        var shapes = (expression.All is null ? 0 : 1) + (expression.Any is null ? 0 : 1)
            + (expression.Not is null ? 0 : 1) + (hasPredicate ? 1 : 0);
        if (shapes != 1) return false;
        if ((expression.All ?? expression.Any) is { } group)
        {
            if (group.Length is < 1 or > 64) return false;
            foreach (var child in group)
                if (!ValidExpression(child, schema, depth + 1, ref visited)) return false;
            return true;
        }

        if (expression.Not is { } operand) return ValidExpression(operand, schema, depth + 1, ref visited);
        if (expression.Field is not { Length: >= 1 and <= 64 } field) return false;
        var type = BoundedObjectSchema.FieldType(schema, field, expression.Operator != "exists");
        if (type is null) return false;
        if (expression.Operator == "exists") return expression.Value.ValueKind == JsonValueKind.Undefined;
        if (!BoundedObjectSchema.AcceptsLiteral(schema, field, expression.Value)) return false;

        return expression.Operator switch
        {
            "equals" or "notEquals" => true,
            "greaterThan" or "greaterThanOrEqual" or "lessThan" or "lessThanOrEqual" => type is "integer" or "number",
            "startsWith" or "endsWith" => type == "string",
            _ => false
        };
    }

    private static bool ValidOutput(TaskFieldCopy[] copy, TaskLiteral[]? values, string outputSchema)
    {
        if (values is null || copy.Length + values.Length > 32 ||
            values.Any(value => value is null || value.Target is not { Length: >= 1 and <= 64 }
                || !BoundedObjectSchema.AcceptsLiteral(outputSchema, value.Target, value.Value))) return false;
        var targets = copy.Select(field => field.Target).Concat(values.Select(value => value.Target)).ToArray();
        return targets.Distinct(StringComparer.Ordinal).Count() == targets.Length &&
            BoundedObjectSchema.CoversRequired(outputSchema, targets);
    }
}
