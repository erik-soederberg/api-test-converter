using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Builds the part of ApiClientFixture that sends requests whose response other tests need (difficulty D4).
/// Each one is sent the first time a test asks for it, and at most once, so the generated tests
/// do not make more calls than Postman and every test can also be run alone.
/// </summary>
internal sealed class SharedRequestsBuilder(string ns, RequestSetupCode requestSetup, VariableFlow flow, SecretMask secrets)
{
    private readonly CodeWriter _code = new(secrets: secrets);
    private readonly Dictionary<TestRequest, SharedRequestCode> _methods = new(ReferenceEqualityComparer.Instance);

    public int TodoCount => _code.TodoCount;

    /// <summary>The method that sends a request, after <see cref="Build"/>, or <see langword="null"/> if it is not shared.</summary>
    public SharedRequestCode? MethodFor(TestRequest request) => _methods.GetValueOrDefault(request);

    /// <summary>The source file, or <see langword="null"/> if no request is shared.</summary>
    /// <param name="aiSetups">The AI's conversions of pre-request scripts, for the requests that have one.</param>
    public string? Build(IReadOnlyDictionary<TestRequest, string> aiSetups)
    {
        if (flow.Producers.Count == 0)
        {
            return null;
        }

        _code.Line($"namespace {ns}.Infrastructure;");
        _code.Line();
        _code.Line("// Requests whose response other tests need. Each one is sent the first time a test asks for it");
        _code.Line("// and then reused, so there are no extra calls and a test can be run alone.");
        _code.Line("public sealed partial class ApiClientFixture");
        _code.OpenBlock();

        if (flow.Producers.Any(aiSetups.ContainsKey))
        {
            _code.Line("// The code from the AI is written as in a test, so these names exist here too.");
            _code.Line("private ApiClientFixture Fixture => this;");
            _code.Line();
            _code.Line("private string Resolve(string text) => Variables.Resolve(text);");
        }

        foreach (var request in flow.Producers)
        {
            _code.Line();
            var start = _code.Position;
            var firstLine = _code.LineNumber;
            WriteMethod(request, aiSetups.GetValueOrDefault(request));
            _methods[request] = new SharedRequestCode(_code.TextFrom(start), firstLine);
        }

        _code.CloseBlock();
        return _code.ToString();
    }

    private void WriteMethod(TestRequest request, string? aiSetup)
    {
        var name = requestSetup.SharedName(request)!;
        var field = "_" + char.ToLowerInvariant(name[0]) + name[1..];
        var variables = string.Join(", ", flow.SharedBy(request).Select(variable => $"\"{CSharpCode.SingleLine(variable)}\""));

        _code.Line($"private Task<ApiResponse>? {field};");
        _code.Line();
        _code.Line($"// Postman request \"{CSharpCode.SingleLine(request.Name)}\". Other tests need {variables} from it.");
        _code.Line($"public Task<ApiResponse> {name}Async()");
        _code.OpenBlock();
        _code.Line($"return {field} ??= SendOnceAsync();");
        _code.Line();
        _code.Line("async Task<ApiResponse> SendOnceAsync()");
        _code.OpenBlock();

        var authExpression = requestSetup.Write(_code, request, inFixture: true, aiSetup);
        _code.Line();
        _code.Line($"return await SendAsync(request, {authExpression});");

        _code.CloseBlock();
        _code.CloseBlock();
    }
}
