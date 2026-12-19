using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;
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
    SecretMask secrets,
    IReadOnlyDictionary<string, AiOutcome> aiOutcomes)
{
    /// <summary>
    /// Members that a test method may not be named after: members of ApiTestBase and object.
    /// A test with such a name would hide them and give a compiler warning.
    /// </summary>
    private static readonly string[] ReservedNames =
        ["Fixture", "Resolve", "SendAsync", "Check", "Equals", "GetHashCode", "GetType", "MemberwiseClone", "ToString", "Finalize"];

    private readonly CodeWriter _code = new(secrets: secrets);
    private readonly List<AiTask> _aiTasks = [];

    public int TestCount { get; private set; }

    public int TodoCount => _code.TodoCount;

    /// <summary>Number of Postman checks that the rules converted.</summary>
    public int CheckCount { get; private set; }

    /// <summary>Number of Postman checks that the AI converted.</summary>
    public int AiCheckCount { get; private set; }

    /// <summary>Number of Postman checks that were left as TODO.</summary>
    public int UnconvertedCheckCount { get; private set; }

    /// <summary>What the rules did not convert and the AI can try.</summary>
    public IReadOnlyList<AiTask> AiTasks => _aiTasks;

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

        // Variables that are saved by the fixture (the token) or by the tests that need them.
        var handled = new HashSet<string>(flow.SharedBy(request), StringComparer.Ordinal);
        var token = ReferenceEquals(tokenSource?.Request, request) ? tokenSource!.Variable : null;
        if (token is not null)
        {
            handled.Add(token);
        }

        var scripts = new[]
        {
            (Source: "the collection", Conversion: ScriptConverter.Convert(suite.Scripts.Test, handled)),
            (Source: "the folder", Conversion: ScriptConverter.Convert(group.Scripts.Test, handled)),
            (Source: "the request", Conversion: ScriptConverter.Convert(request.Scripts.Test, handled)),
        };

        var checks = scripts.SelectMany(s => s.Conversion.Checks).ToList();
        CheckCount += checks.Count;

        var aiChecks = ai?.Answer?.Checks ?? [];
        AiCheckCount += aiChecks.Count;
        new CheckCode(_code).Write(checks, aiChecks);

        if (ai?.Failure is { } failure)
        {
            _code.Line();
            _code.Todo($"The AI did not convert this test. {secrets.Apply(failure)}");
        }

        foreach (var item in ai?.Answer?.NotConverted ?? [])
        {
            _code.Line();
            _code.Todo($"The AI did not convert \"{item.Source}\". {secrets.Apply(item.Reason)}");
        }

        var aiNames = aiChecks.Select(check => check.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var (source, conversion) in scripts)
        {
            foreach (var statement in conversion.HandledElsewhere)
            {
                _code.Line();
                var where = statement.Variable == token ? "Done once by ApiClientFixture" : "Done by the tests that need the value";
                _code.Line($"// {where}: {CSharpCode.SingleLine(secrets.Apply(statement.Source))}");
            }

            var heading = conversion.Checks.Count > 0
                ? $"The rest of the test script from {source} is not converted:"
                : $"Test script from {source} is not converted:";
            var (remaining, remainingChecks) = aiNames.Count == 0
                ? (conversion.Remaining, conversion.UnconvertedCheckCount)
                : ScriptConverter.Without(conversion.Remaining, aiNames);
            UnconvertedCheckCount += remainingChecks;
            _code.ScriptTodo(heading, remaining);
        }

        if (ai?.Answer is { Helpers: var helpers } && !string.IsNullOrWhiteSpace(helpers))
        {
            _code.Line();
            _code.Line(CheckCode.AiComment);
            _code.Code(helpers);
        }

        _code.CloseBlock();

        AddAiTask(
            request,
            methodName,
            _code.TextFrom(start),
            scripts.Select(s => s.Conversion.Remaining).ToList(),
            firstLine,
            _code.LineNumber - 1);
    }

    /// <summary>Adds a task for the AI, if there is something in the scripts that it can convert.</summary>
    private void AddAiTask(TestRequest request, string methodName, string testCode, IReadOnlyList<string?> testScripts, int firstLine, int lastLine)
    {
        // Read one by one: two scripts that both declare "json" are not valid JavaScript together.
        var checkNames = testScripts.SelectMany(ScriptConverter.CheckNames).ToList();
        var testScript = Join(testScripts);

        // A shared request is sent by the fixture, so its pre-request script cannot be placed in the test.
        var preRequestScript = requestSetup.SharedName(request) is not null
            ? null
            : Join(new[] { suite.Scripts, group.Scripts, request.Scripts }.Select(s => PreRequestConverter.Convert(s.PreRequest).Remaining));

        // Code that only controls the run order has no counterpart in xUnit (difficulty D10). It stays as TODO.
        if (testScript is not null
            && testScript.Contains("setNextRequest", StringComparison.Ordinal)
            && checkNames.Count == 0)
        {
            testScript = null;
        }

        if (preRequestScript is not null || testScript is not null)
        {
            _aiTasks.Add(new AiTask(request.Name, className, methodName, testCode, preRequestScript, testScript, checkNames, firstLine, lastLine));
        }
    }

    /// <summary>The scripts of the collection, folder and request as one script, or <see langword="null"/> if all are empty.</summary>
    private static string? Join(IEnumerable<string?> scripts)
    {
        var text = string.Join("\n\n", scripts.Where(script => script is not null));
        return text.Length == 0 ? null : text;
    }
}
