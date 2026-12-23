using System.Globalization;
using System.Text.Json;
using WionAgent.Business.Sdk;
using WionAgent.Runtime.Tasks;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Tasks;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Tasks;

public sealed class DeterministicTaskTests
{
    private const string Input = """{"type":"object","required":["orderId","amount"],"properties":{"orderId":{"type":"string"},"amount":{"type":"number"}},"additionalProperties":false}""";
    private const string Output = """{"type":"object","required":["orderId","decision"],"properties":{"orderId":{"type":"string"},"decision":{"type":"string"}},"additionalProperties":false}""";

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("fr-FR")]
    public void RulesUseInvariantDecimalBoundsAndOrdinalStrings(string culture)
    {
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var task = Compile("rule", new()
            {
                Expression = new()
                {
                    All = [Predicate("amount", "greaterThanOrEqual", 0m),
                    Predicate("amount", "lessThanOrEqual", 10.01m), Predicate("orderId", "startsWith", "I")]
                },
                CopyFields = new()
                {
                    ["orderId"] = "orderId"
                },
                OnTrue = Values("eligible"),
                OnFalse = Values("review")
            });
            var accepted = """{"amount":10.01,"orderId":"I-19"}""";
            var output = DeterministicTaskEvaluator.Evaluate(task, accepted, default);
            Assert.True(output.IsSuccess);
            Assert.Equal("""{"decision":"eligible","orderId":"I-19"}""", output.Value);
            Assert.Equal(output.Value, DeterministicTaskEvaluator.Evaluate(task, accepted, default).Value);
            Assert.Equal("""{"decision":"review","orderId":"\u0131-19"}""",
                DeterministicTaskEvaluator.Evaluate(task, """{"amount":10.01,"orderId":"ı-19"}""", default).Value);
            Assert.Equal("""{"decision":"review","orderId":"I-19"}""",
                DeterministicTaskEvaluator.Evaluate(task, """{"amount":-0.01,"orderId":"I-19"}""", default).Value);
            Assert.False(DeterministicTaskEvaluator.Evaluate(task, """{"orderId":"I-19"}""", default).IsSuccess);
            Assert.False(DeterministicTaskEvaluator.Evaluate(task, """{"amount":1e29,"orderId":"I-19"}""", default).IsSuccess);
        }
        finally { CultureInfo.CurrentCulture = prior; }
    }

    [Fact]
    public void DecisionUsesAuthoredFirstMatchAndExplicitFallback()
    {
        var spec = new TaskDefinitionSpec
        {
            HitPolicy = "FIRST",
            CopyFields = new() { ["orderId"] = "orderId" },
            Rows =
            [
                new() { Expression = Predicate("amount", "greaterThan", 10m), Values = Values("review") },
                new() { Expression = Predicate("amount", "greaterThan", 0m), Values = Values("eligible") }
            ],
            Default = Values("ineligible")
        };
        var task = Compile("decision", spec);
        Assert.Equal("""{"decision":"review","orderId":"I-19"}""",
            DeterministicTaskEvaluator.Evaluate(task, """{"orderId":"I-19","amount":11}""", default).Value);
        Assert.Equal("""{"decision":"ineligible","orderId":"I-19"}""",
            DeterministicTaskEvaluator.Evaluate(task, """{"orderId":"I-19","amount":0}""", default).Value);
        var noMatch = Compile("decision", spec with
        {
            Default = null,
            FailOnNoMatch = true
        });
        Assert.Equal("task_decision_no_match",
            DeterministicTaskEvaluator.Evaluate(noMatch, """{"orderId":"I-19","amount":0}""", default).Error?.Code);
        Assert.Throws<DefinitionException>(() => Compile("decision", spec with { Default = null }));
        Assert.Throws<DefinitionException>(() => Compile("decision", spec with { Rows = [.. Enumerable.Repeat(spec.Rows[0], 33)] }));
    }

    [Fact]
    public void ProjectionAndValidationRequireExactOutputSchema()
    {
        var transform = Compile("transform", new()
        {
            CopyFields = new()
            {
                ["orderId"] = "orderId"
            },
            Literals = Values("review")
        });
        Assert.Equal("""{"decision":"review","orderId":"I-19"}""",
            DeterministicTaskEvaluator.Evaluate(transform, """{"orderId":"I-19","amount":0}""", default).Value);
        Assert.Throws<DefinitionException>(() => Compile("transform", new() { Literals = Values("review") }));

        const string validationOutput = """{"type":"object","required":["valid"],"properties":{"valid":{"type":"boolean"}},"additionalProperties":false}""";
        var check = Compile("validation", new()
        {
            Literals = new()
            {
                ["valid"] = JsonSerializer.SerializeToElement(true)
            }
        },
            validationOutput);
        Assert.Equal("""{"valid":true}""",
            DeterministicTaskEvaluator.Evaluate(check, """{"orderId":"I-19","amount":0}""", default).Value);
        Assert.Equal("task_input_schema",
            DeterministicTaskEvaluator.Evaluate(check, """{"orderId":"I-19","amount":false}""", default).Error?.Code);
    }

    [Fact]
    public void RejectsExpressionsBeyondThePinnedDepthLimit()
    {
        var expression = Predicate("amount", "equals", 0m);
        for (var i = 0; i < 8; i++)
            expression = new()
            {
                Not = expression
            };
        Assert.Throws<DefinitionException>(() => Compile("rule", new()
        {
            Expression = expression,
            CopyFields = new()
            {
                ["orderId"] = "orderId"
            },
            OnTrue = Values("eligible"),
            OnFalse = Values("review")
        }));
    }

    [Fact]
    public void SdkTaskBuilderKeepsTheDeclarativeReference()
    {
        var plan = new WorkflowBuilder("sdk-check", 1, Input, "check").Budget(0, 0)
            .Task("check", "orders.check@1", "input", "end").End("end", "check", "done").Build();
        Assert.Equal("task", plan.Nodes[0].Type);
        Assert.Equal("orders.check@1", plan.Nodes[0].Uses);
    }

    private static CapabilityDefinition Compile(string kind, TaskDefinitionSpec spec, string output = Output) =>
        TaskDefinitionCompiler.Normalize(new()
        {
            ApiVersion = TaskDefinition.Version1,
            Kind = kind,
            Name = "orders.check",
            Version = 1,
            InputSchema = Input,
            OutputSchema = output,
            Spec = spec
        });

    private static TaskExpression Predicate<T>(string field, string op, T value) =>
        new()
        {
            Field = field,
            Operator = op,
            Value = JsonSerializer.SerializeToElement(value)
        };

    private static Dictionary<string, JsonElement> Values(string decision) =>
        new()
        {
            ["decision"] = JsonSerializer.SerializeToElement(decision)
        };
}
