using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Tests.Rules;

public class PreRequestConverterTests
{
    [Theory]
    [InlineData("pm.variables.set(\"x\", \"Anna\");", "Anna")]
    [InlineData("pm.collectionVariables.set('x', 5);", "5")]
    [InlineData("pm.environment.set(\"x\", true);", "true")]
    [InlineData("postman.setGlobalVariable(\"x\", \"Anna\");", "Anna")]
    public void Constant_value_is_converted(string script, string expected)
    {
        var conversion = PreRequestConverter.Convert(script);

        var assignment = Assert.Single(conversion.Assignments);
        Assert.Equal("x", assignment.Variable);
        Assert.Equal(new ConstantPart(expected), Assert.Single(assignment.Parts));
        Assert.Null(conversion.Remaining);
    }

    [Fact]
    public void Text_joined_with_the_current_time_is_converted()
    {
        var conversion = PreRequestConverter.Convert("pm.variables.set(\"title\", \"Ticket \" + Date.now() + \" end\");");

        Assert.Equal(
            new ValuePart[] { new ConstantPart("Ticket "), new TimestampPart(), new ConstantPart(" end") },
            Assert.Single(conversion.Assignments).Parts);
    }

    [Theory]
    [InlineData("pm.variables.set(\"x\", Date.now() + 1000);")] // arithmetic, not text
    [InlineData("pm.variables.set(\"x\", Math.random());")]
    [InlineData("pm.variables.set(name, \"Anna\");")]
    [InlineData("pm.sendRequest(\"http://localhost\", function () {});")]
    [InlineData("if (a) { pm.variables.set(\"x\", 1); }")]
    [InlineData("not valid javascript")]
    public void Everything_else_is_kept(string script)
    {
        var conversion = PreRequestConverter.Convert(script);

        Assert.Empty(conversion.Assignments);
        Assert.Equal(script, conversion.Remaining);
    }

    [Fact]
    public void Only_what_is_not_converted_remains()
    {
        var conversion = PreRequestConverter.Convert("pm.variables.set(\"a\", 1);\nlog(\"x\");");

        Assert.Single(conversion.Assignments);
        Assert.Equal("log(\"x\");", conversion.Remaining);
    }
}
