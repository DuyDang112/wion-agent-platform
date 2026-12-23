using System.Globalization;
using System.Text.Json;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Tasks;

internal static class CanonicalTaskSpec
{
    internal static RuleTaskSpec Normalize(RuleTaskSpec rule) => rule with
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

    internal static ProjectionTaskSpec Normalize(ProjectionTaskSpec projection) =>
        projection with { Literals = projection.Literals.Select(NormalizeLiteral).ToArray() };

    internal static DecisionTaskSpec Normalize(DecisionTaskSpec decision) => decision with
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
}
