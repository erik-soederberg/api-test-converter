using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Writes everything that comes before a request is sent: values from earlier requests (difficulty D4),
/// variables from pre-request scripts (difficulty D2) and the request itself.
/// </summary>
internal sealed class RequestSetupCode
{
    /// <summary>Names (without "Async") that are taken in ApiClientFixture.</summary>
    private static readonly string[] ReservedNames = ["Send", "SendOnce", "Initialize", "Dispose"];

    private readonly TestSuite _suite;
    private readonly VariableFlow _flow;
    private readonly AuthCode _auth;
    private readonly Dictionary<TestRequest, TestGroup> _groups = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TestRequest, string> _sharedNames = new(ReferenceEqualityComparer.Instance);

    public RequestSetupCode(TestSuite suite, VariableFlow flow, AuthCode auth)
    {
        _suite = suite;
        _flow = flow;
        _auth = auth;

        foreach (var group in suite.Groups)
        {
            foreach (var request in group.Requests)
            {
                _groups[request] = group;
            }
        }

        var taken = new HashSet<string>(ReservedNames, StringComparer.OrdinalIgnoreCase);
        foreach (var request in flow.Producers)
        {
            var name = CSharpNames.StartWithLetter(CSharpNames.PascalCase(request.Name, "Request"));
            _sharedNames[request] = CSharpNames.Unique(name, taken);
        }
    }

    /// <summary>
    /// Name (without "Async") of the method in ApiClientFixture that sends the request,
    /// or <see langword="null"/> if no other test needs its response.
    /// </summary>
    public string? SharedName(TestRequest request) => _sharedNames.GetValueOrDefault(request);

    /// <summary>Writes the code, ending with an HttpRequestMessage named "request". Returns the auth expression.</summary>
    /// <param name="code">Where to write.</param>
    /// <param name="request">The request from the model.</param>
    /// <param name="inFixture">Whether the code is a part of ApiClientFixture, or of a test that uses it.</param>
    /// <param name="aiSetup">The AI's conversion of what the rules leave of the pre-request scripts, if there is one.</param>
    public string Write(CodeWriter code, TestRequest request, bool inFixture, string? aiSetup = null)
    {
        var fixture = inFixture ? "" : "Fixture.";
        var keepTodo = string.IsNullOrWhiteSpace(aiSetup);

        foreach (var need in _flow.NeedsOf(request))
        {
            code.Line(
                $"{fixture}SaveFromJson(await {fixture}{SharedName(need.Producer)}Async(), {CSharpCode.Literal(need.Variable.Name)}, " +
                $"{CSharpCode.Literal(need.Producer.Name)}{CheckCode.Path(need.Variable.Path)});");
        }

        // Postman runs the scripts from the outside in: collection, folders, request.
        WriteScript(code, "collection", _suite.Scripts.PreRequest, fixture, keepTodo);
        WriteScript(code, "folder", _groups[request].Scripts.PreRequest, fixture, keepTodo);
        WriteScript(code, "request", request.Scripts.PreRequest, fixture, keepTodo);
        code.Line();

        if (!keepTodo)
        {
            code.Line(CheckCode.AiComment);
            code.Code(aiSetup!);
            code.Line();
        }

        RequestCode.Write(code, request, inFixture ? "Variables.Resolve" : "Resolve");
        return _auth.Expression(request.Auth, code);
    }

    private static void WriteScript(CodeWriter code, string level, string? script, string fixture, bool keepTodo)
    {
        var conversion = PreRequestConverter.Convert(script);

        foreach (var assignment in conversion.Assignments)
        {
            code.Line($"{fixture}Variables.Set({CSharpCode.Literal(assignment.Variable)}, {Value(assignment.Parts)});");
        }

        if (!keepTodo)
        {
            return;
        }

        var heading = conversion.Assignments.Count > 0
            ? $"The rest of the pre-request script from the {level} is not converted:"
            : $"Pre-request script from the {level} is not converted:";
        code.ScriptTodo(heading, conversion.Remaining);
    }

    /// <summary>The parts as a C# string expression, for example <c>"Demo ticket " + DateTimeOffset...</c>.</summary>
    private static string Value(IReadOnlyList<ValuePart> parts)
    {
        const string timestamp = "DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()";

        if (parts is [TimestampPart])
        {
            return timestamp + ".ToString()";
        }

        var expression = string.Join(" + ", parts.Select(part =>
            part is ConstantPart constant ? CSharpCode.Literal(constant.Text) : timestamp));

        // Two numbers first would be added, not joined.
        return parts is [TimestampPart, TimestampPart, ..] ? "\"\" + " + expression : expression;
    }
}
