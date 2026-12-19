using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Writes the checks of one test as C#: all checks in one <c>Assert.Multiple</c>, so every Postman
/// check is run and reported even when an earlier one fails (difficulty D1).
/// </summary>
/// <remarks>
/// An expected JSON object or array is written as a formatted constant before the assertions,
/// so a long expected response stays readable (difficulty D6).
/// </remarks>
internal sealed class CheckCode(CodeWriter code)
{
    /// <summary>Comment before code from the AI.</summary>
    public const string AiComment = "// Converted by AI. Review it against the Postman script.";

    private const string Response = "response";

    private static readonly JsonWriterOptions IndentedJson = new()
    {
        Indented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly List<(string Name, string Json)> _constants = [];

    /// <summary>Writes the checks. Nothing is written if there are none.</summary>
    /// <param name="checks">Checks that the rules converted.</param>
    /// <param name="aiChecks">Checks that the AI converted. They are marked, so a person knows what to review.</param>
    public void Write(IReadOnlyList<Check> checks, IReadOnlyList<AiCheck> aiChecks)
    {
        if (checks.Count + aiChecks.Count == 0)
        {
            return;
        }

        // Render first: rendering decides which constants are needed before Assert.Multiple.
        var rendered = checks
            .Select(check => (check.Name, Assertions: check.Assertions.Select(Render).ToList()))
            .ToList();

        code.Line();
        foreach (var (name, json) in _constants)
        {
            WriteConstant(name, json);
        }

        code.Line("Assert.Multiple(");
        code.Indent();

        for (var i = 0; i < rendered.Count; i++)
        {
            var (name, assertions) = rendered[i];
            var last = i == rendered.Count - 1 && aiChecks.Count == 0;
            var start = $"Check({CSharpCode.Literal(name)}, () =>";

            if (assertions.Count == 1)
            {
                code.Line($"{start} {assertions[0]}){(last ? ");" : ",")}");
            }
            else
            {
                code.Line(start);
                code.OpenBlock();
                foreach (var assertion in assertions)
                {
                    code.Line($"{assertion};");
                }

                code.CloseBlock(last ? "));" : "),");
            }
        }

        for (var i = 0; i < aiChecks.Count; i++)
        {
            code.Line(AiComment);
            code.Line($"Check({CSharpCode.Literal(aiChecks[i].Name)}, () =>");
            code.OpenBlock();
            code.Code(aiChecks[i].Body);
            code.CloseBlock(i == aiChecks.Count - 1 ? "));" : "),");
        }

        code.Unindent();
    }

    private string Render(Assertion assertion) => assertion switch
    {
        StatusEquals status => $"Assert.Equal({status.Code}, {Response}.StatusCode)",
        StatusIsSuccess => $"ResponseAssert.IsSuccess({Response})",
        HeaderExists header => $"ResponseAssert.HasHeader({CSharpCode.Literal(header.Name)}, {Response})",
        HeaderEquals header => $"ResponseAssert.HeaderEquals({CSharpCode.Literal(header.Name)}, {CSharpCode.Literal(header.Value)}, {Response})",
        HeaderContains header => $"ResponseAssert.HeaderContains({CSharpCode.Literal(header.Name)}, {CSharpCode.Literal(header.Value)}, {Response})",
        ResponseTimeBelow time => $"ResponseAssert.TimeBelow({time.Milliseconds.ToString(CultureInfo.InvariantCulture)}, {Response})",
        JsonEquals json => $"JsonAssert.Equal({Expected(json.ExpectedJson)}, {Response}.Json{Path(json.Path)})",
        JsonEqualsVariable variable => $"JsonAssert.EqualsVariable({CSharpCode.Literal(variable.Variable)}, {Response}{Path(variable.Path)})",
        JsonIsType type => $"JsonAssert.IsType({CSharpCode.Literal(type.Type)}, {Response}.Json{Path(type.Path)})",
        JsonHasProperty property => $"JsonAssert.HasProperty({CSharpCode.Literal(property.Property)}, {Response}.Json{Path(property.Path)})",
        JsonLength length => $"JsonAssert.Length({length.Length}, {Response}.Json{Path(length.Path)})",
        TextEquals text => $"TextAssert.Equal({CSharpCode.Literal(text.Expected)}, {Response}.Text)",
        TextContains text => $"Assert.Contains({CSharpCode.Literal(text.Expected)}, {Response}.Text)",
        _ => throw new NotSupportedException($"No C# for {assertion.GetType().Name}."),
    };

    /// <summary>A short value inline; an object or array as a named constant.</summary>
    private string Expected(string json)
    {
        if (!json.StartsWith('{') && !json.StartsWith('['))
        {
            return CSharpCode.Literal(json);
        }

        var name = _constants.Count == 0 ? "expected" : $"expected{_constants.Count + 1}";
        _constants.Add((name, json));
        return name;
    }

    /// <summary>The path as extra arguments: <c>, "items", 0, "id"</c>.</summary>
    public static string Path(JsonPath path) =>
        string.Concat(path.Segments.Select(s =>
            ", " + (s.Index is { } index ? index.ToString(CultureInfo.InvariantCulture) : CSharpCode.Literal(s.Property!))));

    /// <summary>A raw string literal with the JSON formatted on several lines.</summary>
    private void WriteConstant(string name, string json)
    {
        var formatted = Format(json);

        // The delimiter must be longer than any run of quotes in the text.
        var longestRun = 0;
        var run = 0;
        foreach (var c in formatted)
        {
            run = c == '"' ? run + 1 : 0;
            longestRun = Math.Max(longestRun, run);
        }

        var quotes = new string('"', Math.Max(3, longestRun + 1));

        code.Line($"const string {name} = {quotes}");
        code.Indent();
        foreach (var line in formatted.Split('\n'))
        {
            code.Line(line);
        }

        code.Line($"{quotes};");
        code.Unindent();
        code.Line();
    }

    private static string Format(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, IndentedJson))
        {
            document.RootElement.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
