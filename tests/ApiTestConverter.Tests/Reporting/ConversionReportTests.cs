using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Reporting;
using ApiTestConverter.Core.Sources.Postman;

namespace ApiTestConverter.Tests.Reporting;

public class ConversionReportTests
{
    private static readonly string DemoCollection =
        Path.Combine(AppContext.BaseDirectory, "TestData", "tickets.postman_collection.json");

    // ----- The demo collection -----

    [Fact]
    public async Task Demo_report_says_what_is_left_and_why()
    {
        var report = (await GenerateDemoAsync()).Report;

        Assert.Equal(12, report.Requests.Count);
        Assert.Equal(
            [
                ("Only open tickets", "Loop, JavaScript library"),
                ("Sorted newest first", "Function in the script"),
                ("Ticket 1 has two comments with authors", "Loop"),
                ("User matches schema", "JSON schema validation"),
            ],
            report.Requests.SelectMany(r => r.Checks).Where(c => c.ConvertedBy == ConvertedBy.Nothing).Select(c => (c.Name, c.Reason)));
        Assert.Equal(
            [
                new TodoReport("Test script, outside the checks", "Condition (if), Controls the run order"),
                new TodoReport("Pre-request script", "Sends its own request, Saves a variable"),
            ],
            report.Requests.SelectMany(r => r.OtherTodos));
    }

    [Fact]
    public async Task Hard_coded_server_is_flagged()
    {
        var report = (await GenerateDemoAsync()).Report;

        var request = Assert.Single(report.Requests, r => r.Warnings.Count > 0);
        Assert.Equal("Health check", request.Name);
        Assert.Contains("http://localhost:5080,", Assert.Single(request.Warnings));
    }

    [Fact]
    public async Task Report_is_a_file_in_the_project()
    {
        var project = await GenerateDemoAsync();

        var file = Assert.Single(project.Files, f => f.Path == "conversion-report.md");
        Assert.Equal(project.Report.ToMarkdown(), file.Content);
        Assert.Contains("| Converted by rules | 25    | 86 %  |\n", file.Content);
        Assert.Contains("| Left as TODO       | 4     | 14 %  |\n", file.Content);
    }

    // ----- Counting -----

    [Fact]
    public void Checks_inside_an_if_or_a_loop_are_counted()
    {
        var report = ReportFor("""
            if (pm.response.code === 200) {
                pm.test("A", function () { pm.response.to.have.status(200); });
                pm.test("B", function () { pm.response.to.have.status(200); });
            }
            [1, 2].forEach(i => pm.test("Item " + i, () => pm.expect(i).to.be.above(0)));
            """);

        Assert.Equal(3, report.CountOf(ConvertedBy.Nothing));
        Assert.Equal(["A", "B", "(name computed by the script)"], report.Requests[0].Checks.Select(c => c.Name));
        Assert.Empty(report.Requests[0].OtherTodos);
    }

    [Fact]
    public void Script_that_is_not_valid_javascript_is_reported()
    {
        var todo = Assert.Single(ReportFor("pm.test(").Requests[0].OtherTodos);

        Assert.Equal("Not valid JavaScript", todo.Reason);
    }

    [Fact]
    public void Helper_function_is_not_reported_by_itself()
    {
        var report = ReportFor("""
            function isGood(x) { return x > 1; }
            pm.test("A", () => pm.expect(isGood(pm.response.json().x)).to.be.true);
            """);

        Assert.Single(report.Requests[0].Checks);
        Assert.Empty(report.Requests[0].OtherTodos);
    }

    // ----- AI -----

    [Fact]
    public void Checks_from_the_ai_are_counted_apart()
    {
        var answer = new AiAnswer("", [new AiCheck("A", "Assert.True(true);")], "", [new AiNotConverted("B", "Quotes the script: hunter2")]);

        var report = ReportFor(TwoUnknownChecks, AiOutcome.Of(answer));

        Assert.Equal(
            [
                new CheckReport("A", ConvertedBy.Ai),
                new CheckReport("B", ConvertedBy.Nothing, "Loop. The AI did not convert it either"),
            ],
            report.Requests[0].Checks);
        Assert.DoesNotContain("hunter2", report.ToMarkdown());
    }

    [Fact]
    public void One_converted_check_does_not_hide_another_with_the_same_name()
    {
        var answer = new AiAnswer("", [new AiCheck("A", "Assert.True(true);")], "", [new AiNotConverted("A", "Unclear")]);

        var report = ReportFor(TwoUnknownChecks.Replace("\"B\"", "\"A\"", StringComparison.Ordinal), AiOutcome.Of(answer));

        Assert.Equal(1, report.CountOf(ConvertedBy.Ai));
        Assert.Equal(1, report.CountOf(ConvertedBy.Nothing));
    }

    // ----- What the report must not show -----

    [Fact]
    public void Code_from_the_scripts_and_secrets_are_not_in_the_report()
    {
        var request = Request("pm.test(\"Uses top-secret-1\", () => pm.expect(compute(\"private data\")).to.be.ok);") with
        {
            Url = "https://admin:hunter2@example.test/api",
            Auth = new TestAuth(TestAuthKind.Bearer, "bearer", new Dictionary<string, string> { ["token"] = "literal-token-9" }),
        };
        var suite = Suite(request) with { Variables = [new TestVariable("key", "top-secret-1", IsSecret: true)] };

        var text = new XunitProjectGenerator().Generate(suite).Report.ToMarkdown();

        Assert.Contains("Uses {{key}}", text);
        Assert.Contains("hard-coded to https://example.test,", text);
        Assert.Contains("The credential was written directly in Postman", text);
        Assert.DoesNotContain("top-secret-1", text);
        Assert.DoesNotContain("private data", text);
        Assert.DoesNotContain("hunter2", text);
        Assert.DoesNotContain("literal-token-9", text);
    }

    // ----- Format -----

    [Fact]
    public void Names_cannot_break_the_table()
    {
        var report = new ConversionReport("S", [new RequestReport("F", "a | b\n<c>", [new CheckReport("x", ConvertedBy.Rules)], [], [])], []);

        Assert.Contains(@"a \| b \<c>", report.ToMarkdown());
    }

    [Fact]
    public void Collection_without_checks_has_no_shares_and_no_empty_sections()
    {
        var text = new ConversionReport("S", [], []).ToMarkdown();

        Assert.Contains("| Total              | 0     | -     |", text);
        Assert.DoesNotContain("## Left as TODO", text);
        Assert.DoesNotContain("## To look at", text);
    }

    [Theory]
    [InlineData("{{baseUrl}}/api", false)]
    [InlineData("http://{{host}}/api", false)]
    [InlineData("https://{{name}}.example.test/api", false)]
    [InlineData("https://example.test", true)]
    [InlineData("http://localhost:5080/api/{{id}}", true)]
    public void Only_urls_without_a_variable_in_the_server_are_flagged(string url, bool flagged)
    {
        var report = new XunitProjectGenerator().Generate(Suite(Request("") with { Url = url })).Report;

        Assert.Equal(flagged ? 1 : 0, report.Requests[0].Warnings.Count);
    }

    // ----- Helpers -----

    private const string TwoUnknownChecks = """
        pm.test("A", () => pm.response.json().forEach(x => pm.expect(x).to.be.ok));
        pm.test("B", () => pm.response.json().forEach(x => pm.expect(x).to.be.ok));
        """;

    private static async Task<GeneratedProject> GenerateDemoAsync() =>
        new XunitProjectGenerator().Generate(await new PostmanCollectionReader().ReadFileAsync(DemoCollection));

    private static ConversionReport ReportFor(string testScript, AiOutcome? ai = null)
    {
        var generator = new XunitProjectGenerator();
        var suite = Suite(Request(testScript));
        var project = generator.Generate(suite);

        return ai is null
            ? project.Report
            : generator.Generate(suite, aiOutcomes: new Dictionary<string, AiOutcome> { [Assert.Single(project.AiTasks).Id] = ai }).Report;
    }

    private static TestSuite Suite(TestRequest request) =>
        new("Suite", [new TestGroup("Folder", [request], TestScripts.None)], [], TestScripts.None);

    private static TestRequest Request(string testScript) =>
        new("Request", "GET", "{{baseUrl}}/api", [], null, TestAuth.None, new TestScripts(null, testScript));
}
