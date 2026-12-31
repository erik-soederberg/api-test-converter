namespace ApiTestConverter.Core.Rules;

/// <summary>
/// The result of converting one Postman test script: the checks the rules recognized,
/// and the source of everything else.
/// </summary>
/// <param name="Checks">One check per recognized <c>pm.test</c> or <c>tests["..."]</c>, in source order.</param>
/// <param name="Remaining">
/// Source of the statements that were not converted, or <see langword="null"/> if everything was converted.
/// </param>
/// <param name="UnconvertedChecks">Every <c>pm.test</c> and <c>tests["..."]</c> that was not converted, also inside an <c>if</c> or a loop.</param>
/// <param name="HandledElsewhere">
/// Statements that the generated project handles in another way, such as saving the Bearer token.
/// </param>
public sealed record ScriptConversion(
    IReadOnlyList<Check> Checks,
    string? Remaining,
    IReadOnlyList<UnconvertedCheck> UnconvertedChecks,
    IReadOnlyList<HandledStatement> HandledElsewhere)
{
    /// <summary>Nothing to convert.</summary>
    public static ScriptConversion Empty { get; } = new([], null, [], []);
}

/// <summary>A Postman check that the rules did not convert.</summary>
/// <param name="Name">The name given to <c>pm.test</c>, or <see langword="null"/> if it is computed when the script runs.</param>
/// <param name="Reason">What the rules do not handle. Never contains code from the script.</param>
public sealed record UnconvertedCheck(string? Name, string Reason);

/// <summary>A statement that saves <paramref name="Variable"/>, which the generated project does somewhere else.</summary>
public sealed record HandledStatement(string Variable, string Source);

/// <summary>A Postman check (<c>pm.test</c>) with all its assertions. Becomes one entry in <c>Assert.Multiple</c>.</summary>
/// <param name="Name">The name given to <c>pm.test</c>.</param>
/// <param name="Assertions">The assertions in the check, in source order.</param>
/// <param name="NameHasVariables">
/// Whether the name was computed from variables. They are then written as <c>{{name}}</c> in <paramref name="Name"/>.
/// </param>
/// <param name="When">
/// The condition of the <c>if</c> around the check, or <see langword="null"/>. When it is false, the check is not run,
/// as in Postman.
/// </param>
public sealed record Check(string Name, IReadOnlyList<Assertion> Assertions, bool NameHasVariables = false, Condition? When = null);

/// <summary>The condition of an <c>if</c> around checks, with the meaning it has in JavaScript.</summary>
public abstract record Condition;

/// <summary>How two numbers are compared in a condition.</summary>
public enum Relation
{
    Equal,
    NotEqual,
    Above,
    AtLeast,
    Below,
    AtMost,
}

/// <summary>The status code compared with <paramref name="Code"/>, as in <c>pm.response.code === 200</c>.</summary>
public sealed record StatusIs(Relation Relation, int Code) : Condition;

/// <summary>
/// The JSON value at <paramref name="Path"/> is truthy in JavaScript: not missing, null, false, 0 or an empty string.
/// </summary>
public sealed record JsonTruthy(JsonPath Path) : Condition;

/// <summary>The length of the JSON array or string at <paramref name="Path"/> compared with a number, as in <c>items.length > 0</c>.</summary>
public sealed record JsonLengthIs(JsonPath Path, Relation Relation, double Value) : Condition;

/// <summary>The variable has a value that is not empty, as in <c>if (environment.isIntegrationTest)</c>.</summary>
public sealed record VariableTruthy(string Variable) : Condition;

/// <summary>The condition is false (<c>!</c>, or the <c>else</c> branch).</summary>
public sealed record Not(Condition Condition) : Condition;

/// <summary>All conditions are true (<c>&amp;&amp;</c>, or an <c>if</c> inside an <c>if</c>).</summary>
public sealed record All(IReadOnlyList<Condition> Conditions) : Condition
{
    public bool Equals(All? other) => other is not null && Conditions.SequenceEqual(other.Conditions);

    public override int GetHashCode() => Conditions.Count;
}

/// <summary>At least one condition is true (<c>||</c>).</summary>
public sealed record Any(IReadOnlyList<Condition> Conditions) : Condition
{
    public bool Equals(Any? other) => other is not null && Conditions.SequenceEqual(other.Conditions);

    public override int GetHashCode() => Conditions.Count;
}

/// <summary>
/// One assertion on the response. The model is neutral: it says what is checked, not how,
/// so the generator decides the C# and the analyze report can count the kinds.
/// </summary>
public abstract record Assertion;

/// <summary>The status code is exactly <paramref name="Code"/>.</summary>
public sealed record StatusEquals(int Code) : Assertion;

/// <summary>The status code is 2xx (<c>pm.response.to.be.success</c>).</summary>
public sealed record StatusIsSuccess : Assertion;

/// <summary>The status code is one of <paramref name="Codes"/> (<c>to.be.oneOf([200, 201])</c>).</summary>
public sealed record StatusOneOf(IReadOnlyList<int> Codes) : Assertion
{
    public bool Equals(StatusOneOf? other) => other is not null && Codes.SequenceEqual(other.Codes);

    public override int GetHashCode() => Codes.Count;
}

/// <summary>The body is valid JSON (<c>pm.response.to.be.json</c>). The Content-Type header is not checked.</summary>
public sealed record BodyIsJson : Assertion;

/// <summary>The response has the header.</summary>
public sealed record HeaderExists(string Name) : Assertion;

/// <summary>The header has exactly this value.</summary>
public sealed record HeaderEquals(string Name, string Value) : Assertion;

/// <summary>The header value contains this text.</summary>
public sealed record HeaderContains(string Name, string Value) : Assertion;

/// <summary>The response came in less than <paramref name="Milliseconds"/>.</summary>
public sealed record ResponseTimeBelow(double Milliseconds) : Assertion;

/// <summary>The response came in less time than the number of milliseconds in the variable.</summary>
public sealed record ResponseTimeBelowVariable(string Variable) : Assertion;

/// <summary>The JSON value at <paramref name="Path"/> equals <paramref name="ExpectedJson"/>, compared by content.</summary>
public sealed record JsonEquals(JsonPath Path, string ExpectedJson) : Assertion;

/// <summary>
/// The JSON value at <paramref name="Path"/> equals the variable, as it was when the request was sent.
/// Variables are text, so the values are compared as text.
/// </summary>
public sealed record JsonEqualsVariable(JsonPath Path, string Variable) : Assertion;

/// <summary>The JSON value at <paramref name="Path"/> is of a type: string, number, boolean, object, array or null.</summary>
public sealed record JsonIsType(JsonPath Path, string Type) : Assertion;

/// <summary>The JSON object at <paramref name="Path"/> has the property.</summary>
public sealed record JsonHasProperty(JsonPath Path, string Property) : Assertion;

/// <summary>The JSON array or string at <paramref name="Path"/> has this length.</summary>
public sealed record JsonLength(JsonPath Path, int Length) : Assertion;

/// <summary>
/// Whether a JSON value is there, as Chai sees it. A missing last property is <c>undefined</c> in JavaScript,
/// which is not the same as JSON <c>null</c>.
/// </summary>
public enum Presence
{
    /// <summary>Neither missing nor null (<c>to.exist</c>).</summary>
    Exists,

    /// <summary>Not null, but may be missing (<c>to.not.be.null</c>).</summary>
    NotNull,

    /// <summary>Not missing, but may be null (<c>to.not.be.undefined</c>, <c>to.have.jsonBody(path)</c>).</summary>
    Defined,
}

/// <summary>The JSON value at <paramref name="Path"/> is there, in the sense of <paramref name="Presence"/>.</summary>
public sealed record JsonPresent(JsonPath Path, Presence Presence) : Assertion;

/// <summary>The JSON value at <paramref name="Path"/> is a whole number (<c>Number.isInteger</c>).</summary>
public sealed record JsonIsInteger(JsonPath Path) : Assertion;

/// <summary>
/// The JSON value at <paramref name="Path"/>, as text, matches a JavaScript regular expression (<c>/re/.test(x)</c>,
/// <c>to.match(/re/)</c>). The pattern is checked to work in .NET with <c>RegexOptions.ECMAScript</c>.
/// </summary>
public sealed record JsonMatches(JsonPath Path, string Pattern, bool IgnoreCase, bool Multiline) : Assertion;

/// <summary>There is no JSON value at <paramref name="Path"/> (<c>to.be.undefined</c>). Null is a value.</summary>
public sealed record JsonUndefined(JsonPath Path) : Assertion;

/// <summary>
/// The JSON string at <paramref name="Path"/> contains the text, or the array has the value (<c>to.include</c>).
/// <paramref name="ExpectedJson"/> is a string, number, boolean or null.
/// </summary>
public sealed record JsonIncludes(JsonPath Path, string ExpectedJson) : Assertion;

/// <summary>The JSON value at <paramref name="Path"/> is one of the values (<c>to.be.oneOf</c>), each a string, number, boolean or null.</summary>
public sealed record JsonOneOf(JsonPath Path, IReadOnlyList<string> ExpectedJson) : Assertion
{
    public bool Equals(JsonOneOf? other) => other is not null && Path.Equals(other.Path) && ExpectedJson.SequenceEqual(other.ExpectedJson);

    public override int GetHashCode() => ExpectedJson.Count;
}

/// <summary>The JSON string, array or object at <paramref name="Path"/> is not empty (<c>to.not.be.empty</c>).</summary>
public sealed record JsonNotEmpty(JsonPath Path) : Assertion;

/// <summary>A comparison of numbers: greater than, at least, less than or at most.</summary>
public enum Comparison
{
    Above,
    AtLeast,
    Below,
    AtMost,
}

/// <summary>The JSON number at <paramref name="Path"/> compares to <paramref name="Limit"/> (<c>to.be.above(0)</c>).</summary>
public sealed record JsonCompare(JsonPath Path, Comparison Comparison, double Limit) : Assertion;

/// <summary>The length of the JSON array or string at <paramref name="Path"/> compares to <paramref name="Limit"/>.</summary>
public sealed record JsonLengthCompare(JsonPath Path, Comparison Comparison, double Limit) : Assertion;

/// <summary>The response text equals <paramref name="Expected"/>, with line breaks normalized.</summary>
public sealed record TextEquals(string Expected) : Assertion;

/// <summary>The response text contains <paramref name="Expected"/>.</summary>
public sealed record TextContains(string Expected) : Assertion;

/// <summary>A path into a JSON value, for example <c>data.items[0].id</c>.</summary>
public sealed record JsonPath(IReadOnlyList<JsonPathSegment> Segments)
{
    /// <summary>The whole response.</summary>
    public static JsonPath Root { get; } = new([]);

    /// <summary>This path followed by <paramref name="more"/>.</summary>
    public JsonPath Append(IEnumerable<JsonPathSegment> more) => new([.. Segments, .. more]);

    public bool Equals(JsonPath? other) => other is not null && Segments.SequenceEqual(other.Segments);

    public override int GetHashCode() => Segments.Count;

    public override string ToString() =>
        string.Concat(Segments.Select((s, i) => s.Index is { } index ? $"[{index}]" : (i == 0 ? s.Property : $".{s.Property}")));
}

/// <summary>One step in a <see cref="JsonPath"/>: a property name or an array index.</summary>
public sealed record JsonPathSegment(string? Property, int? Index)
{
    public static JsonPathSegment Of(string property) => new(property, null);

    public static JsonPathSegment Of(int index) => new(null, index);
}
