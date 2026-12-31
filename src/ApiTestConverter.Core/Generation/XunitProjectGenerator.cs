using System.Text;
using System.Text.Json;
using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Reporting;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Generates an xUnit project from a test suite: one test class per group and one test per request,
/// on a base structure with settings per environment, authentication and a shared client fixture.
/// </summary>
/// <remarks>
/// Scripts are converted with the rules. What the rules do not recognize is kept as TODO comments with
/// the original lines, so nothing from the source is lost and the generated project still builds.
/// </remarks>
public sealed class XunitProjectGenerator
{
    private const string EnvironmentVariablePrefix = "APITEST_";

    /// <summary>Generates the project in memory. Nothing is written to disk.</summary>
    /// <param name="suite">The test suite to convert.</param>
    /// <param name="environments">
    /// Environments, each written to its own settings file. The first one is the default.
    /// </param>
    /// <param name="aiOutcomes">Answers from the AI, by <see cref="AiTask.Id"/>, when the project is generated again.</param>
    public GeneratedProject Generate(
        TestSuite suite,
        IReadOnlyList<TestEnvironment>? environments = null,
        IReadOnlyDictionary<string, AiOutcome>? aiOutcomes = null)
    {
        ArgumentNullException.ThrowIfNull(suite);
        environments ??= [];
        aiOutcomes ??= new Dictionary<string, AiOutcome>();
        var secrets = SecretMask.For(suite, environments);

        var projectName = CSharpNames.ProjectName(suite.Name) + ".Tests";
        var environmentNames = EnvironmentNames(environments);

        var allVariableKeys = suite.Variables.Concat(environments.SelectMany(e => e.Variables)).Select(v => v.Key);
        var auth = new AuthCode(allVariableKeys);

        // Test classes first: they decide which extra variables AuthCode creates.
        var testClasses = new List<GeneratedFile>();
        var classNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // "A.cs" and "a.cs" clash on Windows.
        var testCount = 0;
        var todoCount = 0;
        var requestReports = new List<RequestReport>();
        var aiTasks = new List<(TestRequest Request, AiTask Task)>();

        // Found first: the token request's test does not need to save the token again.
        var tokenSource = BearerTokenRule.Find(suite);

        var flow = VariableFlow.Analyze(suite, tokenSource);
        var requestSetup = new RequestSetupCode(suite, flow, auth);
        var sharedRequests = new SharedRequestsBuilder(projectName, requestSetup, flow, secrets);
        var common = new CommonChecksBuilder(projectName, suite, secrets, aiOutcomes);

        foreach (var group in suite.Groups)
        {
            var className = CSharpNames.Unique(CSharpNames.ClassName(group.Name), classNames);
            var builder = new TestClassBuilder(projectName, className, suite, group, requestSetup, flow, tokenSource, common, secrets, aiOutcomes);

            testClasses.Add(new GeneratedFile($"{className}.cs", builder.Build()));
            testCount += builder.TestCount;
            todoCount += builder.TodoCount;
            requestReports.AddRange(builder.Reports);
            aiTasks.AddRange(builder.AiTasks);
        }

        var initialize = InitializeMethod(suite, tokenSource, requestSetup, secrets);
        var sharedRequestsFile = sharedRequests.Build(SharedSetups(aiTasks, requestSetup, aiOutcomes));
        todoCount += initialize.TodoCount + sharedRequests.TodoCount + common.TodoCount;

        var secretKeys = SecretKeys(suite, environments, auth);
        var secretEnvironmentVariables = secretKeys.Select(EnvironmentVariableName).ToList();

        var files = new List<GeneratedFile>
        {
            new($"{projectName}.csproj", Template(ProjectFile())),
            new("Directory.Build.props", Template(DirectoryBuildProps())),
            new("appsettings.json", BaseSettings(suite, environmentNames.FirstOrDefault(), secretKeys, auth)),
        };

        for (var i = 0; i < environments.Count; i++)
        {
            files.Add(new GeneratedFile(
                $"appsettings.{environmentNames[i]}.json",
                EnvironmentSettings(environments[i], secretKeys)));
        }

        files.Add(Infrastructure("ApiSettings", projectName, Template(InfrastructureTemplates.ApiSettings)
            .Replace(InfrastructureTemplates.SecretsPlaceholder + "\n", SecretsComment(secretEnvironmentVariables), StringComparison.Ordinal)));
        files.Add(Infrastructure("ApiVariables", projectName, Template(InfrastructureTemplates.ApiVariables)));
        files.Add(Infrastructure("ApiAuth", projectName, Template(InfrastructureTemplates.ApiAuth)));
        files.Add(Infrastructure("AuthHandler", projectName, Template(InfrastructureTemplates.AuthHandler)));
        files.Add(Infrastructure("ApiClientFixture", projectName, Template(InfrastructureTemplates.ApiClientFixture)
            .Replace(InfrastructureTemplates.InitializePlaceholder, initialize.ToString().TrimEnd('\n'), StringComparison.Ordinal)));
        if (sharedRequestsFile is not null)
        {
            files.Add(new GeneratedFile($"Infrastructure/{SharedRequestCode.FileName}", sharedRequestsFile));
        }

        files.Add(Infrastructure("ApiCollection", projectName, Template(InfrastructureTemplates.ApiCollection)));
        files.Add(Infrastructure("SourceOrderer", projectName, Template(InfrastructureTemplates.SourceOrderer)));
        files.Add(Infrastructure("ApiTestBase", projectName, Template(InfrastructureTemplates.ApiTestBase)));
        if (common.Source is not null)
        {
            files.Add(new GeneratedFile($"Infrastructure/{CommonChecksBuilder.FileName}", common.Source));
        }

        files.Add(Infrastructure("ApiResponse", projectName, Template(InfrastructureTemplates.ApiResponse)));
        files.Add(Infrastructure("ResponseAssert", projectName, Template(InfrastructureTemplates.ResponseAssert)));
        files.Add(Infrastructure("JsonAssert", projectName, Template(InfrastructureTemplates.JsonAssert)));
        files.Add(Infrastructure("TextAssert", projectName, Template(InfrastructureTemplates.TextAssert)));
        files.AddRange(testClasses);

        var report = new ConversionReport(secrets.Apply(suite.Name), requestReports, MissingToken(suite, tokenSource));
        files.Add(new GeneratedFile(ConversionReport.FileName, report.ToMarkdown()));

        return new GeneratedProject(
            projectName,
            files,
            suite.Groups.Count,
            testCount,
            todoCount,
            secretEnvironmentVariables,
            environmentNames,
            tokenSource?.Request.Name,
            flow.Producers.Select(request => request.Name).ToList(),
            report,
            new[] { common.AiTask }.OfType<AiTask>()
                .Concat(aiTasks.Select(t => t.Task with { Shared = sharedRequests.MethodFor(t.Request) }))
                    .Select(task => task with { Schemas = Schemas(task, suite, environments) })
                .ToList());
    }

    /// <summary>
    /// The JSON schemas that the scripts of a task read from variables. The value is only sent to the AI when it is a
    /// schema and the variable is not secret: it then describes the response and holds no test data.
    /// </summary>
    private static Dictionary<string, string>? Schemas(AiTask task, TestSuite suite, IReadOnlyList<TestEnvironment> environments)
    {
        var all = suite.Variables.Concat(environments.SelectMany(e => e.Variables)).ToList();
        var environment = environments.FirstOrDefault()?.Variables ?? [];

        var schemas = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (scope, name) in VariableRules.ParsedAsJson(task.TestScript).Concat(VariableRules.ParsedAsJson(task.PreRequestScript)))
        {
            // As in Postman: pm.variables finds the environment before the collection.
            var value = scope switch
            {
                "collectionVariables" => Last(suite.Variables, name),
                "variables" => Last(environment, name) ?? Last(suite.Variables, name),
                "environment" => Last(environment, name),
                _ => null,
            };

            if (value is not null && IsSchema(value) && !all.Any(v => v.Key == name && v.IsSecret))
            {
                schemas[name] = value;
            }
        }

        return schemas.Count == 0 ? null : schemas;

        static string? Last(IEnumerable<TestVariable> variables, string name) => variables.LastOrDefault(v => v.Key == name)?.Value;
    }

    private static bool IsSchema(string value)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && new[] { "$schema", "type", "properties", "items" }.Any(keyword => document.RootElement.TryGetProperty(keyword, out _));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The AI's setup code for requests that the fixture sends. It belongs there and not in the test.</summary>
    private static Dictionary<TestRequest, string> SharedSetups(
        List<(TestRequest Request, AiTask Task)> aiTasks,
        RequestSetupCode requestSetup,
        IReadOnlyDictionary<string, AiOutcome> aiOutcomes)
    {
        var setups = new Dictionary<TestRequest, string>(ReferenceEqualityComparer.Instance);
        foreach (var (request, task) in aiTasks)
        {
            if (requestSetup.SharedName(request) is not null
                && aiOutcomes.GetValueOrDefault(task.Id)?.Answer?.Setup is { } setup
                && !string.IsNullOrWhiteSpace(setup))
            {
                setups[request] = setup;
            }
        }

        return setups;
    }

    /// <summary>
    /// Name of the environment variable that sets a Postman variable in the generated tests,
    /// for example "baseUrl" becomes "APITEST_BASEURL".
    /// </summary>
    /// <remarks>The generated ApiSettings class uses the same rule.</remarks>
    public static string EnvironmentVariableName(string variable)
    {
        ArgumentNullException.ThrowIfNull(variable);

        var name = new StringBuilder(EnvironmentVariablePrefix);
        foreach (var c in variable)
        {
            name.Append(char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');
        }

        return name.ToString();
    }

    /// <summary>File names for the environments, for example "Demo - Local" becomes "DemoLocal".</summary>
    private static List<string> EnvironmentNames(IReadOnlyList<TestEnvironment> environments)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return environments
            .Select(e => CSharpNames.Unique(CSharpNames.PascalCase(e.Name, "Environment"), taken))
            .ToList();
    }

    /// <summary>
    /// Variables whose values must not be written to the files: secret in the collection or in any
    /// environment, and credentials that were written directly in Postman.
    /// </summary>
    private static List<string> SecretKeys(TestSuite suite, IReadOnlyList<TestEnvironment> environments, AuthCode auth) =>
        suite.Variables
            .Concat(environments.SelectMany(e => e.Variables))
            .Where(v => v.IsSecret)
            .Select(v => v.Key)
            .Concat(auth.CreatedVariables)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static string BaseSettings(TestSuite suite, string? defaultEnvironment, List<string> secretKeys, AuthCode auth)
    {
        var entries = suite.Variables
            .Select(v => Entry(v.Key, v.Value, secretKeys))
            .Concat(auth.CreatedVariables.Select(name => new SettingsFiles.Entry(name, "")));

        return SettingsFiles.Base(defaultEnvironment, LastValuePerKey(entries));
    }

    private static string EnvironmentSettings(TestEnvironment environment, List<string> secretKeys) =>
        SettingsFiles.Environment(LastValuePerKey(environment.Variables.Select(v => Entry(v.Key, v.Value, secretKeys))));

    private static SettingsFiles.Entry Entry(string key, string value, List<string> secretKeys) =>
        new(key, secretKeys.Contains(key, StringComparer.Ordinal) ? "" : value);

    /// <summary>A key may only occur once in a JSON object. As in Postman, the last value wins.</summary>
    private static List<SettingsFiles.Entry> LastValuePerKey(IEnumerable<SettingsFiles.Entry> entries)
    {
        var result = new List<SettingsFiles.Entry>();
        foreach (var entry in entries)
        {
            result.RemoveAll(e => e.Key == entry.Key);
            result.Add(entry);
        }

        return result;
    }

    private static string SecretsComment(List<string> secretEnvironmentVariables)
    {
        if (secretEnvironmentVariables.Count == 0)
        {
            return "";
        }

        var comment = new StringBuilder("// Secrets are not written to the settings files. Set them as environment variables:\n");
        foreach (var name in secretEnvironmentVariables)
        {
            comment.Append("//   ").Append(name).Append('\n');
        }

        return comment.ToString();
    }

    /// <summary>The same as the TODO in the fixture, for the report.</summary>
    private static List<string> MissingToken(TestSuite suite, TokenSource? tokenSource) =>
        tokenSource is null && BearerTokenRule.BearerVariable(suite) is { } variable
            ? [$"No request was found that saves the Bearer token \"{variable}\". Set {EnvironmentVariableName(variable)}"]
            : [];

    /// <summary>
    /// The fixture's InitializeAsync: fetches the Bearer token once, if the collection has a request for it.
    /// </summary>
    private static CodeWriter InitializeMethod(TestSuite suite, TokenSource? tokenSource, RequestSetupCode requestSetup, SecretMask secrets)
    {
        var code = new CodeWriter(indent: 1, secrets);

        if (tokenSource is null)
        {
            var variable = BearerTokenRule.BearerVariable(suite);
            if (variable is not null)
            {
                code.Todo(
                    $"No request was found that saves the Bearer token \"{variable}\" from its response. " +
                    $"Set {EnvironmentVariableName(variable)}, or fetch the token here.");
            }

            code.Line("public Task InitializeAsync() => Task.CompletedTask;");
            return code;
        }

        var request = tokenSource.Request;
        code.Line($"// The Bearer token \"{CSharpCode.SingleLine(tokenSource.Variable)}\" is fetched once for all tests,");
        code.Line($"// with the Postman request \"{CSharpCode.SingleLine(request.Name)}\", which saves it from the response.");
        code.Line("public async Task InitializeAsync()");
        code.OpenBlock();
        var authExpression = requestSetup.Write(code, request, inFixture: true);

        code.Line();
        code.Line($"using ApiResponse response = await SendAsync(request, {authExpression});");
        code.Line(
            $"SaveFromJson(response, {CSharpCode.Literal(tokenSource.Variable)}, " +
            $"{CSharpCode.Literal(request.Name)}{CheckCode.Path(tokenSource.JsonPath)});");
        code.CloseBlock();
        return code;
    }

    private static GeneratedFile Infrastructure(string className, string ns, string template) =>
        new($"Infrastructure/{className}.cs", template.Replace(InfrastructureTemplates.NamespacePlaceholder, ns, StringComparison.Ordinal));

    /// <summary>
    /// A template with LF line endings. Raw string literals take the line endings of the source file,
    /// which depend on how Git checked it out (CRLF on Windows with core.autocrlf).
    /// </summary>
    private static string Template(string template) => template.ReplaceLineEndings("\n");

    private static string ProjectFile() =>
        """
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <IsPackable>false</IsPackable>
            <!-- The package versions are set here, even if a parent folder uses central package management. -->
            <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="Microsoft.Extensions.Configuration.Json" Version="10.0.16" />
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" />
            <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
          </ItemGroup>

          <ItemGroup>
            <Using Include="System.Text.RegularExpressions" />
            <Using Include="Xunit" />
          </ItemGroup>

          <ItemGroup>
            <None Update="appsettings*.json" CopyToOutputDirectory="PreserveNewest" />
          </ItemGroup>

        </Project>

        """;

    private static string DirectoryBuildProps() =>
        """
        <Project>
          <!--
            Empty on purpose. MSBuild stops looking in parent folders when it finds this file,
            so the generated project builds the same wherever it is placed.
          -->
        </Project>

        """;
}
