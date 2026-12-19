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
    TokenSource? tokenSource)
{
    /// <summary>
    /// Members that a test method may not be named after: members of ApiTestBase and object.
    /// A test with such a name would hide them and give a compiler warning.
    /// </summary>
    private static readonly string[] ReservedNames =
        ["Fixture", "Resolve", "SendAsync", "Check", "Equals", "GetHashCode", "GetType", "MemberwiseClone", "ToString", "Finalize"];

    private readonly CodeWriter _code = new();

    public int TestCount { get; private set; }

    public int TodoCount => _code.TodoCount;

    /// <summary>Number of Postman checks that the rules converted.</summary>
    public int CheckCount { get; private set; }

    /// <summary>Number of Postman checks that were left as TODO.</summary>
    public int UnconvertedCheckCount { get; private set; }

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
            var authExpression = requestSetup.Write(_code, request, inFixture: false);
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
        UnconvertedCheckCount += scripts.Sum(s => s.Conversion.UnconvertedCheckCount);

        new CheckCode(_code).Write(checks);

        foreach (var (source, conversion) in scripts)
        {
            foreach (var statement in conversion.HandledElsewhere)
            {
                _code.Line();
                var where = statement.Variable == token ? "Done once by ApiClientFixture" : "Done by the tests that need the value";
                _code.Line($"// {where}: {CSharpCode.SingleLine(statement.Source)}");
            }

            var heading = conversion.Checks.Count > 0
                ? $"The rest of the test script from {source} is not converted:"
                : $"Test script from {source} is not converted:";
            _code.ScriptTodo(heading, conversion.Remaining);
        }

        _code.CloseBlock();
    }
}
