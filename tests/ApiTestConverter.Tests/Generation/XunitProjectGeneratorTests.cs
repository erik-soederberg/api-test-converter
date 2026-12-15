using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Sources.Postman;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ApiTestConverter.Tests.Generation;

public class XunitProjectGeneratorTests
{
    private static readonly string DemoCollection =
        Path.Combine(AppContext.BaseDirectory, "TestData", "tickets.postman_collection.json");

    private static readonly string LocalEnvironment =
        Path.Combine(AppContext.BaseDirectory, "TestData", "environments", "local.postman_environment.json");

    private readonly XunitProjectGenerator _generator = new();

    // ----- The demo collection -----

    [Fact]
    public async Task Demo_project_has_one_class_per_folder()
    {
        var project = await GenerateDemoAsync();

        Assert.Equal("ApiTestConverterDemoTickets.Tests", project.Name);
        Assert.Equal(5, project.ClassCount);
        Assert.Equal(
            new[]
            {
                "ApiTestConverterDemoTickets.Tests.csproj", "Directory.Build.props", "ApiClient.cs", "TestVariables.cs",
                "AuthTests.cs", "HealthTests.cs", "TicketsTests.cs", "CommentsTests.cs", "UsersTests.cs",
            },
            project.Files.Select(f => f.Path));
    }

    [Fact]
    public async Task Demo_project_has_one_test_per_request()
    {
        var project = await GenerateDemoAsync();

        var testMethods = CSharpFiles(project)
            .SelectMany(file => Parse(file).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(method => method.AttributeLists.SelectMany(list => list.Attributes).Any(a => a.Name.ToString() == "Fact"))
            .Select(method => method.Identifier.Text)
            .ToList();

        Assert.Equal(12, project.TestCount);
        Assert.Equal(12, testMethods.Count);
        Assert.Contains("Get_ticket_by_id", testMethods);
        Assert.Contains("Get_user_3", testMethods);
    }

    [Fact]
    public async Task Demo_project_has_no_syntax_errors()
    {
        var project = await GenerateDemoAsync();

        foreach (var file in CSharpFiles(project))
        {
            var errors = Parse(file).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
            Assert.True(!errors.Any(), $"{file.Path}: {string.Join("; ", errors)}");
        }
    }

    [Fact]
    public async Task Scripts_become_todo_comments_with_the_original_lines()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        Assert.Contains("// TODO: Pre-request script from the request is not converted:", tickets);
        Assert.Contains("//   pm.variables.set(\"ticketTitle\", \"Demo ticket \" + Date.now());", tickets);
        Assert.Contains("//   pm.collectionVariables.set(\"createdTicketId\", json.id);", tickets);
        Assert.True(project.TodoCount > 0);
    }

    [Fact]
    public async Task Secret_values_are_not_written_to_any_file()
    {
        var project = await GenerateDemoAsync();

        Assert.DoesNotContain(project.Files, f => f.Content.Contains("demo-password", StringComparison.Ordinal));
        Assert.DoesNotContain(project.Files, f => f.Content.Contains("demo-api-key", StringComparison.Ordinal));
        Assert.Equal(new[] { "APITEST_APIPASSWORD", "APITEST_APIKEY" }, project.SecretEnvironmentVariables);
    }

    [Fact]
    public async Task Environment_values_are_written_to_TestVariables()
    {
        var project = await GenerateDemoAsync();

        Assert.Contains("[\"baseUrl\"] = \"http://localhost:5080\",", Content(project, "TestVariables.cs"));
    }

    [Fact]
    public async Task Json_body_gets_its_content_type_on_the_content()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        Assert.Contains("request.Content.Headers.TryAddWithoutValidation(\"Content-Type\"", tickets);
        Assert.DoesNotContain("request.Headers.TryAddWithoutValidation(\"Content-Type\"", tickets);
    }

    // ----- Edge cases -----

    [Fact]
    public void Script_with_unicode_line_separator_stays_in_the_comment()
    {
        var script = $"pm.test(\"x\");{(char)0x2028}var injected = 1; */ }}";
        var project = _generator.Generate(Suite(Request("Request") with { Scripts = new TestScripts(null, script) }));

        var root = Parse(Assert.Single(project.Files, f => f.Path == "FolderTests.cs")).GetRoot();

        Assert.DoesNotContain(root.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v => v.Identifier.Text == "injected");
    }

    [Fact]
    public void Requests_with_the_same_name_get_unique_methods()
    {
        var project = _generator.Generate(Suite(Request("Get user"), Request("Get user")));

        var content = Content(project, "FolderTests.cs");

        Assert.Contains("public async Task Get_user()", content);
        Assert.Contains("public async Task Get_user_2()", content);
    }

    [Fact]
    public void Unsupported_auth_and_body_become_todos()
    {
        var request = Request("Upload") with
        {
            Body = new TestBody(TestBodyKind.Unsupported, null, null, []),
            Auth = new TestAuth(TestAuthKind.Unsupported, "digest", new Dictionary<string, string>()),
        };

        var content = Content(_generator.Generate(Suite(request)), "FolderTests.cs");

        Assert.Contains("// TODO: The request body is of a kind that is not supported", content);
        Assert.Contains("// TODO: Auth of type \"digest\" is not supported.", content);
    }

    [Fact]
    public void Environment_variable_name_is_upper_case_with_prefix()
    {
        Assert.Equal("APITEST_BASEURL", XunitProjectGenerator.EnvironmentVariableName("baseUrl"));
        Assert.Equal("APITEST_API_KEY", XunitProjectGenerator.EnvironmentVariableName("api-key"));
    }

    // ----- Helpers -----

    private async Task<GeneratedProject> GenerateDemoAsync()
    {
        var suite = await new PostmanCollectionReader().ReadFileAsync(DemoCollection);
        var environment = await new PostmanEnvironmentReader().ReadFileAsync(LocalEnvironment);
        return _generator.Generate(suite, environment);
    }

    private static TestSuite Suite(params TestRequest[] requests) =>
        new("Suite", [new TestGroup("Folder", requests, TestScripts.None)], [], TestScripts.None);

    private static TestRequest Request(string name) =>
        new(name, "GET", "{{baseUrl}}/api", [], null, TestAuth.None, TestScripts.None);

    private static IEnumerable<GeneratedFile> CSharpFiles(GeneratedProject project) =>
        project.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.Ordinal));

    private static string Content(GeneratedProject project, string path) =>
        Assert.Single(project.Files, f => f.Path == path).Content;

    /// <summary>Syntax only: checks that the code is valid C#, without compiling it.</summary>
    private static SyntaxTree Parse(GeneratedFile file) =>
        CSharpSyntaxTree.ParseText(file.Content, new CSharpParseOptions(LanguageVersion.Latest), file.Path);
}
