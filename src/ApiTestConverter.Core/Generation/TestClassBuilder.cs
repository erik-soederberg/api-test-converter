using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Generation;

/// <summary>Builds the source of one test class: one test per request in the group.</summary>
internal sealed class TestClassBuilder(string ns, string className, TestSuite suite, TestGroup group, AuthCode auth)
{
    /// <summary>
    /// Members that a test method may not be named after: members of ApiTestBase and object.
    /// A test with such a name would hide them and give a compiler warning.
    /// </summary>
    private static readonly string[] ReservedNames =
        ["Fixture", "Resolve", "SendAsync", "Equals", "GetHashCode", "GetType", "MemberwiseClone", "ToString", "Finalize"];

    private readonly CodeWriter _code = new();

    public int TestCount { get; private set; }

    public int TodoCount => _code.TodoCount;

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

        // Postman runs the scripts from the outside in: collection, folders, request.
        _code.ScriptTodo("Pre-request script from the collection is not converted:", suite.Scripts.PreRequest);
        _code.ScriptTodo("Pre-request script from the folder is not converted:", group.Scripts.PreRequest);
        _code.ScriptTodo("Pre-request script from the request is not converted:", request.Scripts.PreRequest);

        RequestCode.Write(_code, request, "Resolve");
        var authExpression = auth.Expression(request.Auth, _code);

        _code.Line();
        _code.Line($"using var response = await SendAsync(request, {authExpression});");

        _code.ScriptTodo("Test script from the collection is not converted:", suite.Scripts.Test);
        _code.ScriptTodo("Test script from the folder is not converted:", group.Scripts.Test);
        _code.ScriptTodo("Test script from the request is not converted:", request.Scripts.Test);

        _code.CloseBlock();
    }
}
