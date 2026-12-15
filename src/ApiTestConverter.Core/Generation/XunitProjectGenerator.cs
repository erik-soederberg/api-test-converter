using System.Text;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Generates an xUnit project from a test suite: one test class per group and one test per request.
/// </summary>
/// <remarks>
/// Scripts are not converted yet. They are kept as TODO comments with the original lines,
/// so nothing from the source is lost and the generated project still builds.
/// </remarks>
public sealed class XunitProjectGenerator
{
    private const string EnvironmentVariablePrefix = "APITEST_";

    /// <summary>Generates the project in memory. Nothing is written to disk.</summary>
    /// <param name="suite">The test suite to convert.</param>
    /// <param name="environment">Optional environment whose variables override the suite's.</param>
    public GeneratedProject Generate(TestSuite suite, TestEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(suite);

        var projectName = CSharpNames.ProjectName(suite.Name) + ".Tests";
        var variables = MergeVariables(suite.Variables, environment?.Variables ?? []);
        var secrets = variables
            .Where(v => v.IsSecret)
            .Select(v => EnvironmentVariableName(v.Key))
            .ToList();

        var files = new List<GeneratedFile>
        {
            new($"{projectName}.csproj", ProjectFile()),
            new("Directory.Build.props", DirectoryBuildProps()),
            new("ApiClient.cs", ApiClientFile(projectName)),
            new("TestVariables.cs", TestVariablesFile(projectName, variables, environment?.Name)),
        };

        // Ignore case: on Windows, "AuthTests.cs" and "AUTHTests.cs" would be the same file.
        // Class names always end with "Tests", so they cannot clash with ApiClient or TestVariables.
        var classNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var testCount = 0;
        var todoCount = 0;

        foreach (var group in suite.Groups)
        {
            var className = CSharpNames.Unique(CSharpNames.ClassName(group.Name), classNames);
            var testClass = new TestClassBuilder(projectName, className, suite, group);

            files.Add(new GeneratedFile($"{className}.cs", testClass.Build()));
            testCount += testClass.TestCount;
            todoCount += testClass.TodoCount;
        }

        return new GeneratedProject(projectName, files, suite.Groups.Count, testCount, todoCount, secrets);
    }

    /// <summary>
    /// Name of the environment variable that overrides a Postman variable in the generated tests,
    /// for example "baseUrl" becomes "APITEST_BASEURL".
    /// </summary>
    /// <remarks>The generated TestVariables class uses the same rule.</remarks>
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

    /// <summary>
    /// Environment values override collection values, as in Postman. A variable is secret
    /// if it is secret in either place.
    /// </summary>
    private static List<TestVariable> MergeVariables(
        IReadOnlyList<TestVariable> suiteVariables,
        IReadOnlyList<TestVariable> environmentVariables)
    {
        var merged = new List<TestVariable>();
        var indexByKey = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var variable in suiteVariables.Concat(environmentVariables))
        {
            if (indexByKey.TryGetValue(variable.Key, out var index))
            {
                var isSecret = variable.IsSecret || merged[index].IsSecret;
                merged[index] = variable with { IsSecret = isSecret };
            }
            else
            {
                indexByKey[variable.Key] = merged.Count;
                merged.Add(variable);
            }
        }

        return merged;
    }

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
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" />
            <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
          </ItemGroup>

          <ItemGroup>
            <Using Include="Xunit" />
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

    private static string ApiClientFile(string ns)
    {
        var code = new CodeWriter();
        code.Line($"namespace {ns};");
        code.Line();
        code.Line("/// <summary>The HTTP client shared by all tests.</summary>");
        code.Line("public static class ApiClient");
        code.OpenBlock();
        code.Line("public static HttpClient Http { get; } = new();");
        code.CloseBlock();
        return code.ToString();
    }

    private static string TestVariablesFile(string ns, List<TestVariable> variables, string? environmentName)
    {
        var code = new CodeWriter();
        code.Line($"namespace {ns};");
        code.Line();

        var source = environmentName is null
            ? "the Postman collection"
            : $"the Postman collection and the environment \"{CSharpCode.SingleLine(environmentName)}\"";
        code.Line($"// Variables from {source}.");
        code.Line($"// Any variable can be overridden with an environment variable named {EnvironmentVariablePrefix}<NAME>,");
        code.Line($"// for example {EnvironmentVariablePrefix}BASEURL for baseUrl.");

        var secrets = variables.Where(v => v.IsSecret).ToList();
        if (secrets.Count > 0)
        {
            code.Line("// Secrets are not written to this file. Set them as environment variables:");
            foreach (var secret in secrets)
            {
                code.Line($"//   {EnvironmentVariableName(secret.Key)} ({CSharpCode.SingleLine(secret.Key)})");
            }
        }

        code.Line("public static class TestVariables");
        code.OpenBlock();

        code.Line("private static readonly Dictionary<string, string> Values = new()");
        code.OpenBlock();
        foreach (var variable in variables.Where(v => !v.IsSecret))
        {
            code.Line($"[{CSharpCode.Literal(variable.Key)}] = {CSharpCode.Literal(variable.Value)},");
        }

        code.CloseBlock(";");
        code.Line();

        code.Line("/// <summary>Value of a variable, or <see langword=\"null\"/> if it is not set.</summary>");
        code.Line("public static string? Get(string name)");
        code.OpenBlock();
        code.Line("string? fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariableName(name));");
        code.Line("if (fromEnvironment is not null)");
        code.OpenBlock();
        code.Line("return fromEnvironment;");
        code.CloseBlock();
        code.Line();
        code.Line("return Values.TryGetValue(name, out string? value) ? value : null;");
        code.CloseBlock();
        code.Line();

        code.Line("/// <summary>Replaces {{name}} with the value of the variable. Unknown variables are kept.</summary>");
        code.Line("public static string Resolve(string text)");
        code.OpenBlock();
        code.Line("var result = new System.Text.StringBuilder();");
        code.Line("int position = 0;");
        code.Line();
        code.Line("while (true)");
        code.OpenBlock();
        code.Line("int start = text.IndexOf(\"{{\", position, StringComparison.Ordinal);");
        code.Line("int end = start < 0 ? -1 : text.IndexOf(\"}}\", start + 2, StringComparison.Ordinal);");
        code.Line("if (end < 0)");
        code.OpenBlock();
        code.Line("break;");
        code.CloseBlock();
        code.Line();
        code.Line("string? value = Get(text[(start + 2)..end]);");
        code.Line("result.Append(text, position, start - position);");
        code.Line("result.Append(value ?? text[start..(end + 2)]);");
        code.Line("position = end + 2;");
        code.CloseBlock();
        code.Line();
        code.Line("result.Append(text, position, text.Length - position);");
        code.Line("return result.ToString();");
        code.CloseBlock();
        code.Line();

        code.Line($"/// <summary>For example \"baseUrl\" becomes \"{EnvironmentVariablePrefix}BASEURL\".</summary>");
        code.Line("public static string EnvironmentVariableName(string name)");
        code.OpenBlock();
        code.Line($"var builder = new System.Text.StringBuilder({CSharpCode.Literal(EnvironmentVariablePrefix)});");
        code.Line("foreach (char c in name)");
        code.OpenBlock();
        code.Line("builder.Append(char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');");
        code.CloseBlock();
        code.Line();
        code.Line("return builder.ToString();");
        code.CloseBlock();

        code.CloseBlock();
        return code.ToString();
    }

    /// <summary>Builds the source of one test class and counts its tests and TODOs.</summary>
    private sealed class TestClassBuilder(string ns, string className, TestSuite suite, TestGroup group)
    {
        /// <summary>Headers that belong on the content, not on the request, in HttpClient.</summary>
        private static readonly string[] ContentHeaderNames = ["Allow", "Expires", "Last-Modified"];

        private readonly CodeWriter _code = new();

        public int TestCount { get; private set; }

        public int TodoCount { get; private set; }

        public string Build()
        {
            _code.Line($"namespace {ns};");
            _code.Line();
            _code.Line($"// Tests from the Postman folder \"{CSharpCode.SingleLine(group.Name)}\".");
            _code.Line($"public class {className}");
            _code.OpenBlock();

            // A method may not have the same name as its class.
            var methodNames = new HashSet<string>(StringComparer.Ordinal) { className };
            var first = true;

            foreach (var request in group.Requests)
            {
                if (!first)
                {
                    _code.Line();
                }

                first = false;
                WriteTest(CSharpNames.Unique(CSharpNames.MethodName(request.Name), methodNames), request);
            }

            _code.CloseBlock();
            return _code.ToString();
        }

        private void WriteTest(string methodName, TestRequest request)
        {
            TestCount++;

            _code.Line($"// Postman request \"{CSharpCode.SingleLine(request.Name)}\".");
            _code.Line("[Fact]");
            _code.Line($"public async Task {methodName}()");
            _code.OpenBlock();

            // Postman runs the scripts from the outside in: collection, folders, request.
            WriteScriptTodo("Pre-request script", "the collection", suite.Scripts.PreRequest);
            WriteScriptTodo("Pre-request script", "the folder", group.Scripts.PreRequest);
            WriteScriptTodo("Pre-request script", "the request", request.Scripts.PreRequest);

            _code.Line(
                $"using var request = new HttpRequestMessage(new HttpMethod({CSharpCode.Literal(request.Method)}), " +
                $"TestVariables.Resolve({CSharpCode.Literal(request.Url)}));");

            var hasContent = WriteBody(request);
            WriteHeaders(request, hasContent);
            WriteAuthTodo(request.Auth);

            _code.Line();
            _code.Line("using var response = await ApiClient.Http.SendAsync(request);");

            WriteScriptTodo("Test script", "the collection", suite.Scripts.Test);
            WriteScriptTodo("Test script", "the folder", group.Scripts.Test);
            WriteScriptTodo("Test script", "the request", request.Scripts.Test);

            _code.CloseBlock();
        }

        /// <summary>Writes the request body. Returns whether the request has content.</summary>
        private bool WriteBody(TestRequest request)
        {
            var body = request.Body;
            if (body is null)
            {
                return false;
            }

            switch (body.Kind)
            {
                case TestBodyKind.Raw:
                    _code.Line(
                        $"request.Content = new StringContent(TestVariables.Resolve({CSharpCode.Literal(body.Content ?? "")}), " +
                        "System.Text.Encoding.UTF8);");

                    // Postman sets Content-Type from the body language unless a header says otherwise.
                    var mediaType = MediaTypeFor(body.Language);
                    if (mediaType is not null && !request.Headers.Any(h => IsHeader(h, "Content-Type")))
                    {
                        WriteContentHeader("Content-Type", CSharpCode.Literal(mediaType));
                    }

                    return true;

                case TestBodyKind.GraphQl:
                    _code.Line(
                        $"request.Content = new StringContent(TestVariables.Resolve({CSharpCode.Literal(body.Content ?? "")}), " +
                        "System.Text.Encoding.UTF8, \"application/json\");");
                    return true;

                case TestBodyKind.UrlEncoded:
                    _code.Line("request.Content = new FormUrlEncodedContent(");
                    _code.Line("[");
                    foreach (var field in body.Fields)
                    {
                        _code.Line(
                            $"    new KeyValuePair<string, string>(TestVariables.Resolve({CSharpCode.Literal(field.Name)}), " +
                            $"TestVariables.Resolve({CSharpCode.Literal(field.Value)})),");
                    }

                    _code.Line("]);");
                    return true;

                case TestBodyKind.FormData:
                    _code.Line("var form = new MultipartFormDataContent();");
                    foreach (var field in body.Fields)
                    {
                        _code.Line(
                            $"form.Add(new StringContent(TestVariables.Resolve({CSharpCode.Literal(field.Value)})), " +
                            $"TestVariables.Resolve({CSharpCode.Literal(field.Name)}));");
                    }

                    _code.Line("request.Content = form;");
                    return true;

                default:
                    WriteTodo("The request body is of a kind that is not supported (for example a file upload).");
                    return false;
            }
        }

        private void WriteHeaders(TestRequest request, bool hasContent)
        {
            foreach (var header in request.Headers)
            {
                var name = CSharpCode.Literal(header.Name);
                var value = $"TestVariables.Resolve({CSharpCode.Literal(header.Value)})";

                if (IsHeader(header, "Content-Length"))
                {
                    _code.Line("// Content-Length is skipped: HttpClient sets it from the body.");
                }
                else if (!IsContentHeader(header.Name))
                {
                    _code.Line($"request.Headers.TryAddWithoutValidation({name}, {value});");
                }
                else if (hasContent)
                {
                    WriteContentHeader(header.Name, value);
                }
                else
                {
                    _code.Line($"// {CSharpCode.SingleLine(header.Name)} is skipped: the request has no body.");
                }
            }
        }

        /// <summary>Replaces a content header, such as the Content-Type that StringContent sets by default.</summary>
        private void WriteContentHeader(string name, string valueExpression)
        {
            var literal = CSharpCode.Literal(name);
            _code.Line($"request.Content.Headers.Remove({literal});");
            _code.Line($"request.Content.Headers.TryAddWithoutValidation({literal}, {valueExpression});");
        }

        private void WriteAuthTodo(TestAuth auth)
        {
            switch (auth.Kind)
            {
                case TestAuthKind.None:
                    break;
                case TestAuthKind.Basic:
                case TestAuthKind.Bearer:
                case TestAuthKind.ApiKey:
                    WriteTodo($"{auth.Kind} auth is not converted yet.");
                    break;
                case TestAuthKind.OAuth2:
                    WriteTodo("OAuth 2.0 is not supported. Add the token yourself.");
                    break;
                default:
                    WriteTodo($"Auth of type \"{CSharpCode.SingleLine(auth.SourceType)}\" is not supported.");
                    break;
            }
        }

        private void WriteScriptTodo(string kind, string source, string? script)
        {
            if (string.IsNullOrWhiteSpace(script))
            {
                return;
            }

            _code.Line();
            WriteTodo($"{kind} from {source} is not converted:");
            foreach (var line in CSharpCode.CommentLines(script.Trim()))
            {
                _code.Line(line.Length == 0 ? "//" : $"//   {line}");
            }

            _code.Line();
        }

        private void WriteTodo(string text)
        {
            TodoCount++;
            _code.Line($"// TODO: {text}");
        }

        private static string? MediaTypeFor(string? language) => language?.ToLowerInvariant() switch
        {
            "json" => "application/json",
            "xml" => "application/xml",
            "html" => "text/html",
            "javascript" => "application/javascript",
            "text" => "text/plain",
            _ => null,
        };

        private static bool IsHeader(TestHeader header, string name) =>
            string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase);

        private static bool IsContentHeader(string name) =>
            name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase)
            || ContentHeaderNames.Contains(name, StringComparer.OrdinalIgnoreCase);
    }
}
