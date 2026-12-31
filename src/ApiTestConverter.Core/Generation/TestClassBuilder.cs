using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Reporting;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Core.Generation;

/// <summary>Builds the source of one test class: one test per request in the group.</summary>
internal sealed class TestClassBuilder(
    string ns,
    string className,
    TestSuite suite,
    TestGroup group,
    RequestSetupCode requestSetup,
    VariableFlow flow,
    TokenSource? tokenSource,
    CommonChecksBuilder common,
    SecretMask secrets,
    IReadOnlyDictionary<string, AiOutcome> aiOutcomes)
{
    /// <summary>
    /// Members that a test method may not be named after: members of ApiTestBase and object.
    /// A test with such a name would hide them and give a compiler warning.
    /// </summary>
    private static readonly string[] ReservedNames =
        ["Fixture", "Resolve", "SendAsync", "Check", "CommonChecks", "Equals", "GetHashCode", "GetType", "MemberwiseClone", "ToString", "Finalize"];

    private readonly CodeWriter _code = new(secrets: secrets);
    private readonly List<(TestRequest Request, AiTask Task)> _aiTasks = [];
    private readonly List<RequestReport> _reports = [];

    public int TestCount { get; private set; }

    public int TodoCount => _code.TodoCount;

    /// <summary>What was converted, one per request.</summary>
    public IReadOnlyList<RequestReport> Reports => _reports;

    /// <summary>What the rules did not convert and the AI can try, with the request that each task is about.</summary>
    public IReadOnlyList<(TestRequest Request, AiTask Task)> AiTasks => _aiTasks;

    public string Build()
    {
        _code.Line($"using {ns}.Infrastructure;");
        _code.Line();
        _code.Line($"namespace {ns};");
        _code.Line();
        _code.Line($"// Tests from the Postman folder \"{CSharpCode.SingleLine(group.Name)}\".");
        _code.Line("[Collection(ApiCollection.Name)]");
        _code.Line($"public class {className}(ApiClientFixture fixture) : ApiTestBase(fixture)");
        _code.OpenBlock();

        // A method may not have the same name as its class either.
        var methodNames = new HashSet<string>(ReservedNames, StringComparer.Ordinal) { className };

        foreach (var request in group.Requests)
        {
            _code.Line();
            WriteTest(CSharpNames.Unique(CSharpNames.MethodName(request.Name), methodNames), request);
        }

        _code.CloseBlock();
        return _code.ToString();
    }

    private void WriteTest(string methodName, TestRequest request)
    {
        TestCount++;
        var start = _code.Position;
        var firstLine = _code.LineNumber;
        var ai = aiOutcomes.GetValueOrDefault($"{className}.{methodName}");

        _code.Line($"// Postman request \"{CSharpCode.SingleLine(request.Name)}\".");
        _code.Line("[Fact]");
        _code.Line($"public async Task {methodName}()");
        _code.OpenBlock();

        if (requestSetup.SharedName(request) is { } sharedName)
        {
            _code.Line("// Sent once by ApiClientFixture, because other tests need values from the response.");
            _code.Line($"var response = await Fixture.{sharedName}Async();");
        }
        else
        {
            var authExpression = requestSetup.Write(_code, request, inFixture: false, ai?.Answer?.Setup);
            _code.Line();
            _code.Line($"using var response = await SendAsync(request, {authExpression});");
        }

        // Variables that are saved by the fixture (the token) or by the tests that need them, and variables
        // that nothing reads, so saving them changes no test.
        var handled = new HashSet<string>(flow.SharedBy(request), StringComparer.Ordinal);
        handled.UnionWith(VariableRules.ChangedIn(group.Scripts.Test).Concat(VariableRules.ChangedIn(request.Scripts.Test)).Where(v => !flow.IsRead(v)));
        var token = ReferenceEquals(tokenSource?.Request, request) ? tokenSource!.Variable : null;
        if (token is not null)
        {
            handled.Add(token);
        }

        var scripts = new[]
        {
            (Source: "the folder", Conversion: ScriptConverter.Convert(group.Scripts.Test, handled)),
            (Source: "the request", Conversion: ScriptConverter.Convert(request.Scripts.Test, handled)),
        };

        var checks = scripts.SelectMany(s => s.Conversion.Checks).ToList();

        var aiChecks = ai?.Answer?.Checks ?? [];
        new CheckCode(_code).Write(checks, aiChecks, common.HasChecks);
        WriteAiTodos(_code, ai, secrets);

        var aiNames = aiChecks.Select(check => check.Name).ToList();
        var unconverted = new List<UnconvertedCheck>();
        var leftovers = new List<string?>();

        foreach (var (source, conversion) in scripts)
        {
            foreach (var statement in conversion.HandledElsewhere)
            {
                _code.Line();
                var where = statement.Variable == token ? "Done once by ApiClientFixture"
                    : flow.IsRead(statement.Variable) ? "Done by the tests that need the value"
                    : "Not needed, nothing in the collection reads the variable";
                _code.Line($"// {where}: {CSharpCode.SingleLine(secrets.Apply(statement.Source))}");
            }

            var heading = conversion.Checks.Count > 0
                ? $"The rest of the test script from {source} is not converted:"
                : $"Test script from {source} is not converted:";
            var (remaining, remainingChecks) = aiChecks.Count == 0
                ? (conversion.Remaining, conversion.UnconvertedChecks)
                : ScriptConverter.Without(conversion.Remaining, aiNames);
            unconverted.AddRange(remainingChecks);
            leftovers.Add(remaining);
            _code.ScriptTodo(heading, remaining);
        }

        WriteAiHelpers(_code, ai);
        _code.CloseBlock();

        _reports.Add(new RequestReporter(suite, group, secrets).Report(request, checks, unconverted, leftovers, ai, common));
        AddAiTask(
            request,
            methodName,
            _code.TextFrom(start),
            scripts.Select(s => s.Conversion.Remaining).ToList(),
            firstLine,
            _code.LineNumber - 1);
    }

    /// <summary>Writes why the AI did not convert something.</summary>
    public static void WriteAiTodos(CodeWriter code, AiOutcome? ai, SecretMask secrets)
    {
        if (ai?.Failure is { } failure)
        {
            code.Line();
            code.Todo($"The AI did not convert this test. {secrets.Apply(failure)}");
        }

        foreach (var item in ai?.Answer?.NotConverted ?? [])
        {
            code.Line();
            code.Todo($"The AI did not convert \"{item.Source}\". {secrets.Apply(item.Reason)}");
        }
    }

    /// <summary>Writes the functions that the checks from the AI use, last in the method.</summary>
    public static void WriteAiHelpers(CodeWriter code, AiOutcome? ai)
    {
        if (ai?.Answer is { Helpers: var helpers } && !string.IsNullOrWhiteSpace(helpers))
        {
            code.Line();
            code.Line(CheckCode.AiComment);
            code.Code(helpers);
        }
    }

    /// <summary>Adds a task for the AI, if there is something in the scripts that it can convert.</summary>
    private void AddAiTask(TestRequest request, string methodName, string testCode, IReadOnlyList<string?> testScripts, int firstLine, int lastLine)
    {
        // Read one by one: two scripts that both declare "json" are not valid JavaScript together.
        var checkNames = testScripts.SelectMany(ScriptConverter.CheckNames).ToList();
        var testScript = Join(testScripts);

        var preRequestScript = Join(new[] { suite.Scripts, group.Scripts, request.Scripts }
            .Select(s => PreRequestConverter.Convert(s.PreRequest).Remaining));

        // Code that only controls the run order has no counterpart in xUnit (difficulty D10). It stays as TODO.
        if (testScript is not null
            && testScript.Contains("setNextRequest", StringComparison.Ordinal)
            && checkNames.Count == 0)
        {
            testScript = null;
        }

        if (preRequestScript is not null || testScript is not null)
        {
            var task = new AiTask(request.Name, className, methodName, testCode, preRequestScript, testScript, checkNames, firstLine, lastLine);
            _aiTasks.Add((request, task));
        }
    }

    /// <summary>The scripts of the collection, folder and request as one script, or <see langword="null"/> if all are empty.</summary>
    private static string? Join(IEnumerable<string?> scripts)
    {
        var text = string.Join("\n\n", scripts.Where(script => script is not null));
        return text.Length == 0 ? null : text;
    }
}
