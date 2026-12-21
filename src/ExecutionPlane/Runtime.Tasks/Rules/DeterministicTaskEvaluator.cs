using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Tasks;

public static class DeterministicTaskEvaluator
{
    public static Result<string> Evaluate(CapabilityDefinition capability, string input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!JsonPayload.IsValid(input) || !BoundedObjectSchema.Validate(input, capability.InputSchema))
            return RuntimeErrors.Fail<string>("task_input_schema");

        using var document = JsonDocument.Parse(input);
        var value = document.RootElement;
        switch (capability.TaskSpec)
        {
            case { Semantics: TaskSpec.RuleV1, Rule: { } rule }
                when RuleTaskRules.IsValid(rule, capability.InputSchema, capability.OutputSchema):
                var result = Matches(rule.Expression, value, ct) ? rule.OnTrue : rule.OnFalse;
                return Output(value, rule.CopyFields, result, capability.OutputSchema);
            case { Semantics: TaskSpec.DecisionV1, Decision: { } decision }
                when RuleTaskRules.IsValid(decision, capability.InputSchema, capability.OutputSchema):
                var selected = decision.Rows.FirstOrDefault(row => Matches(row.Expression, value, ct))?.Values ?? decision.Default;
                return selected is null ? RuntimeErrors.Fail<string>("task_decision_no_match") :
                    Output(value, decision.CopyFields, selected, capability.OutputSchema);
            case { Semantics: TaskSpec.TransformV1 or TaskSpec.ValidationV1, Projection: { } projection } spec
                when RuleTaskRules.IsValid(projection, capability.InputSchema, capability.OutputSchema,
                    spec.Semantics == TaskSpec.ValidationV1):
                return Output(value, projection.CopyFields, projection.Literals, capability.OutputSchema);
            default:
                return RuntimeErrors.Fail<string>("task_program_invalid");
        }
    }

    private static bool Matches(TaskExpression expression, JsonElement input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (expression.All is { } all) return all.All(child => Matches(child, input, ct));
        if (expression.Any is { } any) return any.Any(child => Matches(child, input, ct));
        if (expression.Not is { } not) return !Matches(not, input, ct);
        if (expression.Operator == "exists") return input.TryGetProperty(expression.Field!, out _);

        var field = input.GetProperty(expression.Field!);
        var expected = expression.Value;
        if (expression.Operator == "startsWith")
            return field.GetString()!.StartsWith(expected.GetString()!, StringComparison.Ordinal);
        if (expression.Operator == "endsWith")
            return field.GetString()!.EndsWith(expected.GetString()!, StringComparison.Ordinal);

        var comparison = field.ValueKind switch
        {
            JsonValueKind.String => string.CompareOrdinal(field.GetString(), expected.GetString()),
            JsonValueKind.Number => field.GetDecimal().CompareTo(expected.GetDecimal()),
            _ => field.GetBoolean().CompareTo(expected.GetBoolean())
        };

        return expression.Operator switch
        {
            "equals" => comparison == 0,
            "notEquals" => comparison != 0,
            "greaterThan" => comparison > 0,
            "greaterThanOrEqual" => comparison >= 0,
            "lessThan" => comparison < 0,
            "lessThanOrEqual" => comparison <= 0,
            _ => throw new InvalidOperationException("Unvalidated task operator.")
        };
    }

    private static Result<string> Output(JsonElement input, TaskFieldCopy[] copyFields, TaskLiteral[] literals, string schema)
    {
        var output = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var copy in copyFields) output.Add(copy.Target, input.GetProperty(copy.Field));
        foreach (var literal in literals) output.Add(literal.Target, literal.Value);
        var json = JsonSerializer.Serialize(output);
        return JsonPayload.IsValid(json) && BoundedObjectSchema.Validate(json, schema)
            ? Result<string>.Success(json) : RuntimeErrors.Fail<string>("task_output_schema");
    }
}
