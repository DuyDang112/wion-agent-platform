using System.Text.Json;
using System.Text.Json.Serialization;

namespace WionAgent.Workflow.Definitions;

/// <summary>Immutable task semantics stored inside the existing canonical capability.</summary>
public sealed record TaskSpec(string Semantics)
{
    public const string HttpV1 = "http-v1";
    public const string RuleV1 = "rule-v1";
    public const string HttpHandler = "task.http.v1";
    public const string RuleHandler = "task.rule.v1";
    public const string DecisionV1 = "decision-v1";
    public const string TransformV1 = "transform-v1";
    public const string ValidationV1 = "validation-v1";
    public const string DecisionHandler = "task.decision.v1";
    public const string TransformHandler = "task.transform.v1";
    public const string ValidationHandler = "task.validation.v1";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HttpTaskSpec? Http { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RuleTaskSpec? Rule { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DecisionTaskSpec? Decision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectionTaskSpec? Projection { get; init; }
}

public sealed record TaskFieldCopy(string Target, string Field);

public sealed record TaskLiteral(string Target, JsonElement Value);

public sealed record HttpTaskSpec(Guid ConnectionVersionId, Guid OperationVersionId, string OperationDigest,
    TaskFieldCopy[] PathParameters, TaskFieldCopy[] QueryParameters, TaskFieldCopy[] BodyFields);

public sealed record RuleTaskSpec(TaskExpression Expression, TaskFieldCopy[] CopyFields, TaskLiteral[] OnTrue, TaskLiteral[] OnFalse);

public sealed record TaskDecisionRow(TaskExpression Expression, TaskLiteral[] Values);

public sealed record DecisionTaskSpec(TaskFieldCopy[] CopyFields, TaskDecisionRow[] Rows,
    TaskLiteral[]? Default, bool FailOnNoMatch);

public sealed record ProjectionTaskSpec(TaskFieldCopy[] CopyFields, TaskLiteral[] Literals);

public sealed record TaskExpression
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TaskExpression[]? All { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TaskExpression[]? Any { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TaskExpression? Not { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Field { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Operator { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Value { get; init; }
}
