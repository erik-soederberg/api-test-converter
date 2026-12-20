using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Reporting;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Builds the part of ApiTestBase with the checks that Postman runs after every request: the test script
/// of the collection. They are written once, and each test calls the method for its own response.
/// </summary>
internal sealed class CommonChecksBuilder
{
    public const string FileName = ClassName + ".cs";

    private const string ClassName = "ApiTestBase.CommonChecks";
    private const string MethodName = "CommonChecks";

    /// <summary>The call from a test.</summary>
    public const string Call = MethodName + "(response)";

    private readonly CodeWriter _code;

    public CommonChecksBuilder(string ns, TestSuite suite, SecretMask secrets, IReadOnlyDictionary<string, AiOutcome> aiOutcomes)
    {
        _code = new CodeWriter(secrets: secrets);

        var conversion = ScriptConverter.Convert(suite.Scripts.Test);
        if (conversion.Checks.Count == 0 && conversion.Remaining is null)
        {
            return;
        }

        var ai = aiOutcomes.GetValueOrDefault($"{ClassName}.{MethodName}");
        var aiChecks = ai?.Answer?.Checks ?? [];
        var (remaining, unconverted) = aiChecks.Count == 0
            ? (conversion.Remaining, conversion.UnconvertedChecks)
            : ScriptConverter.Without(conversion.Remaining, aiChecks.Select(check => check.Name).ToList());

        HasChecks = conversion.Checks.Count + aiChecks.Count > 0;
        Remaining = remaining;
        Reports = RequestReporter.Checks(conversion.Checks, unconverted, ai, secrets);

        _code.Line($"namespace {ns}.Infrastructure;");
        _code.Line();
        _code.Line("// The test script of the Postman collection, which runs after every request.");
        _code.Line("public abstract partial class ApiTestBase");
        _code.OpenBlock();

        var start = _code.Position;
        var firstLine = _code.LineNumber;
        WriteMethod(conversion, aiChecks, ai, remaining, secrets);

        // Without a check there is nothing that the AI can answer with.
        var checkNames = ScriptConverter.CheckNames(conversion.Remaining);
        if (checkNames.Count > 0)
        {
            AiTask = new AiTask(
                "Every request in the collection", ClassName, MethodName, _code.TextFrom(start), null,
                conversion.Remaining, checkNames, firstLine, _code.LineNumber - 1, RunsInEveryTest: true);
        }

        _code.CloseBlock();
        Source = _code.ToString();
    }

    /// <summary>The source file, or <see langword="null"/> if the collection has no test script.</summary>
    public string? Source { get; }

    /// <summary>Whether there is anything for the tests to call.</summary>
    public bool HasChecks { get; }

    /// <summary>What is left of the script, or <see langword="null"/>.</summary>
    public string? Remaining { get; }

    /// <summary>The checks, for the report. They are counted for every request, as Postman does.</summary>
    public IReadOnlyList<CheckReport> Reports { get; } = [];

    /// <summary>What the AI can try, or <see langword="null"/>. It is asked once and not once per request.</summary>
    public AiTask? AiTask { get; }

    public int TodoCount => _code.TodoCount;

    private void WriteMethod(ScriptConversion conversion, IReadOnlyList<AiCheck> aiChecks, AiOutcome? ai, string? remaining, SecretMask secrets)
    {
        _code.Line("/// <summary>Checks for every response. Each test has them in its <c>Assert.Multiple</c>.</summary>");
        _code.Line($"protected Action[] {MethodName}(ApiResponse response)");
        _code.OpenBlock();
        new CheckCode(_code).WriteList(conversion.Checks, aiChecks);
        TestClassBuilder.WriteAiTodos(_code, ai, secrets);
        _code.ScriptTodo("This part of the test script from the collection is not converted:", remaining);
        TestClassBuilder.WriteAiHelpers(_code, ai);
        _code.CloseBlock();
    }
}
