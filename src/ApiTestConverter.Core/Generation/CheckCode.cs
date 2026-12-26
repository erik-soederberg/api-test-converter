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
    /// <param name="withCommon">Whether the checks for every request are included too.</param>
    public void Write(IReadOnlyList<Check> checks, IReadOnlyList<AiCheck> aiChecks, bool withCommon)
    {
        if (checks.Count + aiChecks.Count == 0)
        {
            if (withCommon)
            {
                code.Line();
                code.Line($"Assert.Multiple({CommonChecksBuilder.Call});");
            }

            return;
        }

        var rendered = RenderWithConstants(checks);

        code.Line(withCommon ? "Assert.Multiple([" : "Assert.Multiple(");
        code.Indent();
        if (withCommon)
        {
            code.Line($".. {CommonChecksBuilder.Call},");
        }

        WriteEntries(rendered, aiChecks, afterLast: withCommon ? "," : ");");
        code.Unindent();
        if (withCommon)
        {
            code.Line("]);");
        }
    }

    /// <summary>Writes the checks as a list that is returned from a method.</summary>
    public void WriteList(IReadOnlyList<Check> checks, IReadOnlyList<AiCheck> aiChecks)
    {
        if (checks.Count + aiChecks.Count == 0)
        {
            code.Line("return [];");
            return;
        }

        var rendered = RenderWithConstants(checks);

        code.Line("return");
        code.Line("[");
        code.Indent();
        WriteEntries(rendered, aiChecks, afterLast: ",");
        code.Unindent();
        code.Line("];");
    }

    /// <summary>The assertions as C#. The constants that they need are written first.</summary>
    private List<(string Name, List<string> Assertions, string? When)> RenderWithConstants(IReadOnlyList<Check> checks)
    {
        var rendered = checks
            .Select(check => (Name(check), check.Assertions.Select(Render).ToList(), check.When is null ? null : Condition(check.When)))
            .ToList();

        code.Line();
        foreach (var (name, json) in _constants)
        {
            WriteConstant(name, json);
        }

        return rendered;
    }

    private static string Name(Check check) =>
        check.NameHasVariables ? $"{Response}.Variables.Resolve({CSharpCode.Literal(check.Name)})" : CSharpCode.Literal(check.Name);

    private void WriteEntries(List<(string Name, List<string> Assertions, string? When)> rendered, IReadOnlyList<AiCheck> aiChecks, string afterLast)
    {
        for (var i = 0; i < rendered.Count; i++)
        {
            var (name, assertions, when) = rendered[i];
            var after = i == rendered.Count - 1 && aiChecks.Count == 0 ? afterLast : ",";
            var start = $"Check({name}, () =>";

            if (when is not null)
            {
                // The check is only run when the condition of the Postman if is true.
                code.Line(start);
                code.OpenBlock();
                code.Line($"if ({when})");
                code.OpenBlock();
                foreach (var assertion in assertions)
                {
                    code.Line($"{assertion};");
                }

                code.CloseBlock();
                code.CloseBlock(")" + after);
            }
            else if (assertions.Count == 1)
            {
                code.Line($"{start} {assertions[0]}){after}");
            }
            else
            {
                code.Line(start);
                code.OpenBlock();
                foreach (var assertion in assertions)
                {
                    code.Line($"{assertion};");
                }

                code.CloseBlock(")" + after);
            }
        }

        for (var i = 0; i < aiChecks.Count; i++)
        {
            code.Line(AiComment);
            code.Line($"Check({CSharpCode.Literal(aiChecks[i].Name)}, () =>");
            code.OpenBlock();
            code.Code(aiChecks[i].Body);
            code.CloseBlock(")" + (i == aiChecks.Count - 1 ? afterLast : ","));
        }
    }

    private string Render(Assertion assertion) => assertion switch
    {
        StatusEquals status => $"Assert.Equal({status.Code}, {Response}.StatusCode)",
        StatusIsSuccess => $"ResponseAssert.IsSuccess({Response})",
        StatusOneOf oneOf => $"Assert.Contains({Response}.StatusCode, new[] {{ {string.Join(", ", oneOf.Codes)} }})",
        BodyIsJson => $"ResponseAssert.IsJson({Response})",
        JsonPresent present => present.Presence switch
        {
            Presence.Exists => $"JsonAssert.Exists({Response}.Json{Path(present.Path)})",
            Presence.NotNull => $"JsonAssert.NotNull({Response}.Json{Path(present.Path)})",
            _ => $"JsonAssert.Defined({Response}.Json{Path(present.Path)})",
        },
        JsonIsInteger integer => $"JsonAssert.IsInteger({Response}.Json{Path(integer.Path)})",
        JsonMatches matches => $"Assert.Matches(new Regex({Verbatim(matches.Pattern)}, {RegexOptionsOf(matches)}), JsonAssert.TextAt({Response}.Json{Path(matches.Path)}))",
        JsonUndefined undefined => $"JsonAssert.Undefined({Response}.Json{Path(undefined.Path)})",
        JsonIncludes includes => $"JsonAssert.Includes({CSharpCode.Literal(includes.ExpectedJson)}, {Response}.Json{Path(includes.Path)})",
        JsonOneOf oneOf => $"JsonAssert.OneOf([{string.Join(", ", oneOf.ExpectedJson.Select(CSharpCode.Literal))}], {Response}.Json{Path(oneOf.Path)})",
        JsonNotEmpty notEmpty => $"JsonAssert.NotEmpty({Response}.Json{Path(notEmpty.Path)})",
        JsonCompare compare => $"JsonAssert.Compare(Comparison.{compare.Comparison}, {Number(compare.Limit)}, {Response}.Json{Path(compare.Path)})",
        JsonLengthCompare compare => $"JsonAssert.CompareLength(Comparison.{compare.Comparison}, {Number(compare.Limit)}, {Response}.Json{Path(compare.Path)})",
        HeaderExists header => $"ResponseAssert.HasHeader({CSharpCode.Literal(header.Name)}, {Response})",
        HeaderEquals header => $"ResponseAssert.HeaderEquals({CSharpCode.Literal(header.Name)}, {CSharpCode.Literal(header.Value)}, {Response})",
        HeaderContains header => $"ResponseAssert.HeaderContains({CSharpCode.Literal(header.Name)}, {CSharpCode.Literal(header.Value)}, {Response})",
        ResponseTimeBelow time => $"ResponseAssert.TimeBelow({time.Milliseconds.ToString(CultureInfo.InvariantCulture)}, {Response})",
        ResponseTimeBelowVariable time => $"ResponseAssert.TimeBelowVariable({CSharpCode.Literal(time.Variable)}, {Response})",
        JsonEquals json => $"JsonAssert.Equal({Expected(json.ExpectedJson)}, {Response}.Json{Path(json.Path)})",
        JsonEqualsVariable variable => $"JsonAssert.EqualsVariable({CSharpCode.Literal(variable.Variable)}, {Response}{Path(variable.Path)})",
        JsonIsType type => $"JsonAssert.IsType({CSharpCode.Literal(type.Type)}, {Response}.Json{Path(type.Path)})",
        JsonHasProperty property => $"JsonAssert.HasProperty({CSharpCode.Literal(property.Property)}, {Response}.Json{Path(property.Path)})",
        JsonLength length => $"JsonAssert.Length({length.Length}, {Response}.Json{Path(length.Path)})",
        TextEquals text => $"TextAssert.Equal({CSharpCode.Literal(text.Expected)}, {Response}.Text)",
        TextContains text => $"Assert.Contains({CSharpCode.Literal(text.Expected)}, {Response}.Text)",
        _ => throw new NotSupportedException($"No C# for {assertion.GetType().Name}."),
    };

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A condition as a C# expression.</summary>
    private static string Condition(Condition condition) => condition switch
    {
        StatusIs status => $"{Response}.StatusCode {Operator(status.Relation)} {status.Code}",
        JsonTruthy truthy => $"JsonAssert.IsTruthy({Response}.Json{Path(truthy.Path)})",
        JsonLengthIs length => $"JsonAssert.LengthOf({Response}.Json{Path(length.Path)}) {Operator(length.Relation)} {Number(length.Value)}",
        VariableTruthy variable => $"!string.IsNullOrEmpty({Response}.Variables.Get({CSharpCode.Literal(variable.Variable)}))",
        Not { Condition: VariableTruthy variable } => $"string.IsNullOrEmpty({Response}.Variables.Get({CSharpCode.Literal(variable.Variable)}))",
        Not not => $"!({Condition(not.Condition)})",
        All all => string.Join(" && ", all.Conditions.Select(c => c is Any ? $"({Condition(c)})" : Condition(c))),
        Any any => string.Join(" || ", any.Conditions.Select(c => c is All ? $"({Condition(c)})" : Condition(c))),
        _ => throw new NotSupportedException($"No C# for {condition.GetType().Name}."),
    };

    private static string Operator(Relation relation) => relation switch
    {
        Relation.Equal => "==",
        Relation.NotEqual => "!=",
        Relation.Above => ">",
        Relation.AtLeast => ">=",
        Relation.Below => "<",
        _ => "<=",
    };

    /// <summary>A verbatim string, so the backslashes of a regular expression stay as they are.</summary>
    private static string Verbatim(string text) => "@\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string RegexOptionsOf(JsonMatches matches) =>
        "RegexOptions.ECMAScript"
        + (matches.IgnoreCase ? " | RegexOptions.IgnoreCase" : "")
        + (matches.Multiline ? " | RegexOptions.Multiline" : "");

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
