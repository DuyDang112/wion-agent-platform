using WionAgent.Workflow.Serialization;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Serialization;

public sealed class YamlTests
{
    [Theory]
    [InlineData("name: foo\nname: bar")]
    [InlineData("name: &a foo\nentrypoint: *a")]
    [InlineData("name: foo\n---\nname: bar")]
    [InlineData("name: foo\nunexpected: 1")]
    public void YamlRejectsAmbiguity(string yaml) =>
        Assert.ThrowsAny<Exception>(() => YamlDefinitionReader.ReadWorkflow(yaml));

}
