using System.Text.RegularExpressions;
using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Sources.Postman;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ApiTestConverter.Tests.Ai;

public partial class AiPromptTests
{
    private static readonly string TestData = Path.Combine(AppContext.BaseDirectory, "TestData");

    // ----- Tasks -----

    [Fact]
    public async Task Demo_has_a_task_for_each_request_that_the_rules_could_not_finish()
    {
        var (project, _) = await GenerateDemoAsync();

        // "Delete created ticket" only has setNextRequest left (D10), which stays as TODO.
        Assert.Equal(
            new[] { "List open tickets", "Add comment to new ticket", "List comments for ticket 1", "Get user 3" },
            project.AiTasks.Select(t => t.RequestName));
        Assert.Equal(project.UnconvertedCheckCount, project.AiTasks.Sum(t => t.CheckNames.Count));
    }

    [Fact]
    public async Task Task_has_only_what_is_left_and_the_generated_test()
    {
        var (project, _) = await GenerateDemoAsync();
        var task = project.AiTasks.Single(t => t.RequestName == "List open tickets");

        Assert.Equal(new[] { "Only open tickets", "Sorted newest first" }, task.CheckNames);
        Assert.Contains("function isSortedNewestFirst(items)", task.TestScript);
        Assert.DoesNotContain("Status code is 200", task.TestScript);
        Assert.Null(task.PreRequestScript);
        Assert.Contains("public async Task List_open_tickets()", task.TestCode);
        Assert.DoesNotContain("Create_ticket", task.TestCode);
    }

    [Fact]
    public void Scripts_of_the_folder_and_the_request_are_one_task_and_that_of_the_collection_its_own()
    {
        const string Declaration = "const json = pm.response.json();\n";
        var request = new TestRequest("A", "GET", "/", [], null, TestAuth.None, new TestScripts(null, Declaration + "if (json.a) { pm.test(\"Inner\", function () { check(json); }); }"));
        var suite = new TestSuite("Suite", [new TestGroup("Folder", [request], Script("Folder"))], [], Script("Collection"));

        var tasks = new XunitProjectGenerator().Generate(suite).AiTasks;

        Assert.Equal(2, tasks.Count);
        Assert.True(tasks[0].RunsInEveryTest);
        Assert.Equal(new[] { "Collection" }, tasks[0].CheckNames);
        Assert.Contains("protected Action[] CommonChecks(ApiResponse response)", tasks[0].TestCode);
        Assert.Equal(new[] { "Folder", "Inner" }, tasks[1].CheckNames);

        static TestScripts Script(string name) => new(null, Declaration + $"pm.test(\"{name}\", function () {{ check(json); }});");
    }

    // ----- Prompt -----

    [Fact]
    public async Task Prompt_has_the_scripts_and_the_same_instructions_for_every_task()
    {
        var (project, secrets) = await GenerateDemoAsync();
        var prompts = project.AiTasks.ToDictionary(t => t.RequestName, t => AiPrompt.For(t, secrets));

        Assert.Single(prompts.Values.Select(p => p.System).Distinct());
        Assert.Contains("<pre_request_script>\npm.sendRequest({", prompts["Add comment to new ticket"].User);
        Assert.DoesNotContain("<pre_request_script>", prompts["Get user 3"].User);
        Assert.All(prompts.Values, p => Assert.Contains("<generated_test>", p.User));
    }

    [Fact]
    public void Secrets_are_not_in_the_prompt()
    {
        var environment = new TestEnvironment("Local", [new("apiKey", "demo-api-key", true)]);
        var request = new TestRequest(
            "A", "GET", "/?key=demo-api-key", [], null, TestAuth.None,
            new TestScripts("login({ password: \"hunter\" });", "pm.test(\"X\", function () { check(\"demo-api-key\"); });"));
        var suite = new TestSuite("Suite", [new TestGroup("Folder", [request], TestScripts.None)], [], TestScripts.None);

        var task = Assert.Single(new XunitProjectGenerator().Generate(suite, [environment]).AiTasks);
        var prompt = AiPrompt.For(task, SecretMask.For(suite, [environment]));

        Assert.DoesNotContain("demo-api-key", prompt.User);
        Assert.DoesNotContain("hunter", prompt.User);
        Assert.Contains("check(\"{{apiKey}}\")", prompt.User);
    }

    // ----- Schemas in variables -----

    [Theory]
    [InlineData("pm.collectionVariables.get(\"schema\")", "{\"type\":\"object\",\"required\":[\"id\"]}", false, true)]
    [InlineData("pm.variables.get(\"schema\")", "{\"properties\":{\"id\":{\"type\":\"integer\"}}}", false, true)]
    [InlineData("pm.collectionVariables.get(\"schema\")", "{\"type\":\"object\"}", true, false)]
    [InlineData("pm.collectionVariables.get(\"schema\")", "{\"name\":\"Anna\"}", false, false)]
    [InlineData("pm.collectionVariables.get(\"schema\")", "not json", false, false)]
    public void Only_a_schema_that_is_not_secret_is_sent_with_the_script(string read, string value, bool secret, bool sent)
    {
        var request = new TestRequest("A", "GET", "/", [], null, TestAuth.None, new TestScripts(null, $"pm.test(\"Schema\", () => pm.response.to.have.jsonSchema(JSON.parse({read})));"));
        var suite = new TestSuite("Suite", [new TestGroup("Folder", [request], TestScripts.None)], [new TestVariable("schema", value, secret)], TestScripts.None);

        var task = Assert.Single(new XunitProjectGenerator().Generate(suite).AiTasks);
        var prompt = AiPrompt.For(task, SecretMask.For(suite, [])).User;

        Assert.Equal(sent, prompt.Contains($"<schema_variables>\nschema = {value}\n</schema_variables>", StringComparison.Ordinal));
        Assert.Equal(sent, prompt.Contains("<schema_variables>", StringComparison.Ordinal));
    }

    [Fact]
    public void A_variable_that_is_only_read_is_not_sent()
    {
        var request = new TestRequest("A", "GET", "/", [], null, TestAuth.None, new TestScripts(null, "pm.test(\"Name\", () => check(pm.collectionVariables.get(\"schema\")));"));
        var suite = new TestSuite("Suite", [new TestGroup("Folder", [request], TestScripts.None)], [new TestVariable("schema", "{\"type\":\"object\"}", false)], TestScripts.None);

        var task = Assert.Single(new XunitProjectGenerator().Generate(suite).AiTasks);

        Assert.Null(task.Schemas);
    }

    // ----- The rule files -----

    [Fact]
    public async Task Rule_files_only_mention_members_that_exist_in_the_generated_project()
    {
        var (project, secrets) = await GenerateDemoAsync();
        var members = PublicMembers(project);
        var instructions = AiPrompt.For(project.AiTasks[0], secrets).System;

        var mentioned = Mention().Matches(instructions)
            .Select(m => (Class: ClassOf(m.Groups["owner"].Value), Member: m.Groups["member"].Value))
            .Distinct()
            .ToList();

        Assert.NotEmpty(mentioned);
        Assert.All(mentioned, m => Assert.Contains(m.Member, members[m.Class]));
    }

    [Fact]
    public async Task Rule_files_describe_every_assertion_helper()
    {
        var (project, secrets) = await GenerateDemoAsync();
        var members = PublicMembers(project);
        var instructions = AiPrompt.For(project.AiTasks[0], secrets).System;

        foreach (var helper in new[] { "JsonAssert", "ResponseAssert", "TextAssert" })
        {
            Assert.All(members[helper], member => Assert.Contains($"{helper}.{member}(", instructions));
        }
    }

    [Fact]
    public async Task Examples_in_the_rule_files_are_valid_csharp()
    {
        var (project, secrets) = await GenerateDemoAsync();
        var examples = CSharpExample().Matches(AiPrompt.For(project.AiTasks[0], secrets).System).Select(m => m.Groups["code"].Value).ToList();

        Assert.NotEmpty(examples);
        Assert.All(examples, example =>
        {
            var code = $"class C {{ async Task M() {{ {example} }} }}";
            Assert.DoesNotContain(CSharpSyntaxTree.ParseText(code).GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        });
    }

    // ----- Helpers -----

    private static async Task<(GeneratedProject Project, SecretMask Secrets)> GenerateDemoAsync()
    {
        var suite = await new PostmanCollectionReader().ReadFileAsync(Path.Combine(TestData, "tickets.postman_collection.json"));
        var environment = await new PostmanEnvironmentReader().ReadFileAsync(Path.Combine(TestData, "environments", "local.postman_environment.json"));
        return (new XunitProjectGenerator().Generate(suite, [environment]), SecretMask.For(suite, [environment]));
    }

    /// <summary>Public members of each class in the generated Infrastructure folder.</summary>
    private static Dictionary<string, HashSet<string>> PublicMembers(GeneratedProject project) =>
        project.Files
            .Where(f => f.Path.StartsWith("Infrastructure/", StringComparison.Ordinal))
            .SelectMany(f => CSharpSyntaxTree.ParseText(f.Content).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
            .GroupBy(type => type.Identifier.Text)
            .ToDictionary(
                group => group.Key,
                group => group.SelectMany(type => type.Members).Where(m => m.Modifiers.Any(SyntaxKind.PublicKeyword)).Select(Name).ToHashSet());

    private static string Name(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax method => method.Identifier.Text,
        PropertyDeclarationSyntax property => property.Identifier.Text,
        _ => "",
    };

    private static string ClassOf(string owner) => owner switch
    {
        "response" => "ApiResponse",
        "Fixture" => "ApiClientFixture",
        "Variables" => "ApiVariables",
        _ => owner,
    };

    [GeneratedRegex(@"\b(?<owner>JsonAssert|ResponseAssert|TextAssert|ApiAuth|Fixture|Variables|(?<!pm\.)response)\.(?<member>[A-Z]\w+)")]
    private static partial Regex Mention();

    [GeneratedRegex(@"```csharp\n(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex CSharpExample();
}
