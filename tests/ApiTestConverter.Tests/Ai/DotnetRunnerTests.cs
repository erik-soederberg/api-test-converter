using System.Xml.Linq;
using ApiTestConverter.Core.Ai;

namespace ApiTestConverter.Tests.Ai;

/// <summary>Reading the output of the dotnet command. The command itself is not run here.</summary>
public class DotnetRunnerTests
{
    [Theory]
    [InlineData("C:\\my project\\TicketsTests.cs(27,8): error CS1501: No overload for method 'All' takes 3 arguments [C:\\my project\\Demo.csproj]")]
    [InlineData("/home/me/out/TicketsTests.cs(27,8): error CS1501: No overload for method 'All' takes 3 arguments [/home/me/out/Demo.csproj]")]
    public void Compiler_error_is_read_once(string line)
    {
        var errors = DotnetRunner.ParseErrors($"  Restored\r\n{line}\r\n\r\nBuild FAILED.\r\n\r\n{line}\r\n    1 Error(s)\r\n");

        Assert.Equal(new BuildError("TicketsTests.cs", 27, "CS1501: No overload for method 'All' takes 3 arguments"), Assert.Single(errors));
    }

    [Fact]
    public void Warnings_are_not_errors()
    {
        Assert.Empty(DotnetRunner.ParseErrors("C:\\a\\A.cs(1,1): warning CS0168: The variable is never used [C:\\a\\a.csproj]"));
    }

    [Fact]
    public void Test_results_are_read_from_trx()
    {
        var trx = XDocument.Parse(
            """
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Demo.Tests.ATests.One" outcome="Passed" />
                <UnitTestResult testName="Demo.Tests.ATests.Two" outcome="Failed">
                  <Output><ErrorInfo><Message>Check: expected 1</Message><StackTrace>at</StackTrace></ErrorInfo></Output>
                </UnitTestResult>
              </Results>
            </TestRun>
            """);

        Assert.Equal(
            new[] { new TestOutcome("Demo.Tests.ATests.One", true, ""), new TestOutcome("Demo.Tests.ATests.Two", false, "Check: expected 1") },
            DotnetRunner.ParseResults(trx));
    }
}
