using System.Text.RegularExpressions;
using Acornima.Ast;

namespace ApiTestConverter.Core.Rules;

/// <summary>
/// Recognizes one assertion in a Postman script, such as <c>pm.response.to.have.status(200)</c>
/// or <c>pm.expect(json.id).to.eql(1)</c>, and turns it into an <see cref="Assertion"/>.
/// Anything that is not recognized gives <see langword="null"/>; the caller then keeps the source as a TODO.
/// </summary>
internal static class AssertionRules
{
    /// <summary>
    /// Chai's language chains: words that only make an assertion readable, such as "to" and "be".
    /// "not" is left out on purpose: only a few matchers handle it, see <see cref="Matcher"/>.
    /// </summary>
    private static readonly HashSet<string> ChainWords =
        ["to", "be", "been", "is", "that", "which", "and", "has", "have", "with", "at", "of", "same", "but", "does", "still", "also", "a", "an"];

    private static readonly HashSet<string> JsonTypes = ["string", "number", "boolean", "object", "array", "null"];

    /// <summary>Chai's number comparisons and their aliases.</summary>
    private static readonly Dictionary<string, Comparison> Comparisons = new(StringComparer.Ordinal)
    {
        ["above"] = Comparison.Above,
        ["gt"] = Comparison.Above,
        ["greaterThan"] = Comparison.Above,
        ["least"] = Comparison.AtLeast,
        ["gte"] = Comparison.AtLeast,
        ["greaterThanOrEqual"] = Comparison.AtLeast,
        ["below"] = Comparison.Below,
        ["lt"] = Comparison.Below,
        ["lessThan"] = Comparison.Below,
        ["most"] = Comparison.AtMost,
        ["lte"] = Comparison.AtMost,
        ["lessThanOrEqual"] = Comparison.AtMost,
    };

    /// <summary>The words of a chain such as <c>to.not.have.length.above</c>, apart from the matcher.</summary>
    /// <param name="Negated">The chain has "not".</param>
    /// <param name="OfLength">The chain has "length" before the matcher, so a comparison is made on the length.</param>
    private readonly record struct Chain(bool Negated, bool OfLength);

    /// <summary>
    /// An assertion statement: <c>pm.response.to...</c> or <c>pm.expect(subject)...</c>.
    /// </summary>
    public static Assertion? FromExpectation(Expression expression, Aliases aliases)
    {
        // Split "pm.expect(x).to.be.below(5)" into its start (pm.expect(x) or pm.response),
        // the words after it (to, be, below) and the arguments of the last call (5).
        var called = expression is CallExpression;
        IReadOnlyList<Expression> arguments = expression is CallExpression call ? [.. call.Arguments] : [];
        var current = expression is CallExpression c ? c.Callee : expression;

        var words = new List<string>();
        while (current is MemberExpression { Computed: false, Property: Identifier word } member && !IsPmResponse(member))
        {
            words.Insert(0, word.Name);
            current = member.Object;
        }

        if (words.Count == 0 || ChainOf(words.Take(words.Count - 1).ToList()) is not { } chain)
        {
            return null;
        }

        var matcher = words[^1];

        if (IsPmResponse(current))
        {
            return chain == default ? ResponseMatcher(matcher, called, arguments) : null;
        }

        if (current is CallExpression { Arguments.Count: 1 } expect && IsMember(expect.Callee, "pm", "expect"))
        {
            // pm.expect(pm.response).to.have.status(200) is the same as pm.response.to.have.status(200).
            if (IsPmResponse(expect.Arguments[0]))
            {
                return chain == default ? ResponseMatcher(matcher, called, arguments) : null;
            }

            return SubjectOf(expect.Arguments[0], aliases) is { } subject
                ? Matcher(subject, matcher, called, arguments, chain, aliases)
                : null;
        }

        return null;
    }

    /// <summary>
    /// The chain words before the matcher, or <see langword="null"/> if one of them is not known.
    /// "not" and "length" may each come once.
    /// </summary>
    private static Chain? ChainOf(IReadOnlyList<string> words)
    {
        var negated = words.Count(w => w == "not");
        var ofLength = words.Count(w => w is "length" or "lengthOf");

        return negated <= 1 && ofLength <= 1 && words.All(w => w is "not" or "length" or "lengthOf" || ChainWords.Contains(w))
            ? new Chain(negated == 1, ofLength == 1)
            : null;
    }

    /// <summary>
    /// A condition that is true when the check passes, as in the legacy syntax
    /// <c>tests["Status is 200"] = responseCode.code === 200;</c>.
    /// </summary>
    public static Assertion? FromCondition(Expression expression, Aliases aliases)
    {
        switch (expression)
        {
            case BinaryExpression { Operator: Acornima.Operator.StrictEquality or Acornima.Operator.Equality } equality:
                // Either side may be the expected value: "code === 200" or "200 === code".
                return (SubjectOf(equality.Left, aliases) is { } left ? Matcher(left, "eql", true, [equality.Right], default, aliases) : null)
                    ?? (SubjectOf(equality.Right, aliases) is { } right ? Matcher(right, "eql", true, [equality.Left], default, aliases) : null);

            // responseTime < 500, json.items.length > 0. A JSON value itself is left out: JavaScript turns
            // the text "5" into a number in "json.count > 0", but Chai's above does not.
            case BinaryExpression
            {
                Operator: Acornima.Operator.LessThan or Acornima.Operator.LessThanOrEqual
                    or Acornima.Operator.GreaterThan or Acornima.Operator.GreaterThanOrEqual,
            } comparison when SubjectOf(comparison.Left, aliases) is Subject.ResponseTime or Subject.JsonLength:
                var matcher = comparison.Operator switch
                {
                    Acornima.Operator.LessThan => "below",
                    Acornima.Operator.LessThanOrEqual => "most",
                    Acornima.Operator.GreaterThan => "above",
                    _ => "least",
                };
                return Matcher(SubjectOf(comparison.Left, aliases)!, matcher, true, [comparison.Right], default, aliases);

            // responseBody.has("x") or pm.response.text().includes("x")
            case CallExpression { Callee: MemberExpression { Computed: false, Property: Identifier { Name: "has" or "includes" } } callee, Arguments.Count: 1 } call
                when SubjectOf(callee.Object, aliases) is Subject.Text:
                return JsonLiteral.String(call.Arguments[0]) is { } text ? new TextContains(text) : null;

            default:
                // postman.getResponseHeader("X") on its own: the header exists.
                return HeaderName(expression) is { } header ? new HeaderExists(header) : null;
        }
    }

    /// <summary>
    /// A local variable that holds the parsed response or a part of it, for example
    /// <c>const json = pm.response.json();</c>. Returns the path, or <see langword="null"/>.
    /// </summary>
    public static JsonPath? JsonPathOf(Expression expression, Aliases aliases)
    {
        var segments = new List<JsonPathSegment>();
        var current = expression;

        while (current is MemberExpression member)
        {
            JsonPathSegment? segment = member switch
            {
                { Computed: false, Property: Identifier name } => JsonPathSegment.Of(name.Name),
                { Computed: true, Property: StringLiteral name } => JsonPathSegment.Of(name.Value),
                { Computed: true, Property: var index } when JsonLiteral.Integer(index) is >= 0 and var i => JsonPathSegment.Of(i),
                _ => null,
            };

            if (segment is null)
            {
                return null;
            }

            segments.Insert(0, segment);
            current = member.Object;
        }

        if (IsJsonOfResponse(current))
        {
            return new JsonPath(segments);
        }

        return current is Identifier alias && aliases.TryGet(alias.Name, out var basePath)
            ? basePath.Append(segments)
            : null;
    }

    /// <summary>Assertions on <c>pm.response</c> itself, such as <c>pm.response.to.have.status(200)</c>.</summary>
    private static Assertion? ResponseMatcher(string matcher, bool called, IReadOnlyList<Expression> arguments)
    {
        switch (matcher)
        {
            case "status" when called && arguments.Count == 1:
                return JsonLiteral.Integer(arguments[0]) is { } code ? new StatusEquals(code) : null;

            case "header" when called && arguments.Count == 1:
                return JsonLiteral.String(arguments[0]) is { } name ? new HeaderExists(name) : null;

            case "header" when called && arguments.Count == 2:
                return JsonLiteral.String(arguments[0]) is { } header && JsonLiteral.String(arguments[1]) is { } value
                    ? new HeaderEquals(header, value)
                    : null;

            // In Postman, ok is exactly 200 (with the reason "OK"); success is any 2xx.
            case "ok" when !called:
                return new StatusEquals(200);

            case "success" when !called:
                return new StatusIsSuccess();

            // Postman parses the body; the Content-Type header is not checked.
            case "json" when !called:
            case "jsonBody" when called && arguments.Count == 0:
                return new BodyIsJson();

            // jsonBody("data.id") is lodash _.has: the path is there, also if the value is null.
            case "jsonBody" when called && arguments.Count == 1:
                return LodashPath(arguments[0]) is { } path ? new JsonPresent(path, Presence.Defined) : null;

            // jsonBody("data.id", 7) is _.has and then _.isEqual: compared by content.
            case "jsonBody" when called && arguments.Count == 2:
                return LodashPath(arguments[0]) is { } valuePath && JsonLiteral.ToJson(arguments[1]) is { } expected
                    ? new JsonEquals(valuePath, expected)
                    : null;

            default:
                return null;
        }
    }

    /// <summary>
    /// A lodash path such as <c>"data.items[0].id"</c>, or <see langword="null"/>. Quoted names and names that are
    /// only digits are left out: lodash then means a property or an index depending on the value.
    /// </summary>
    private static JsonPath? LodashPath(Expression expression)
    {
        if (JsonLiteral.String(expression) is not { Length: > 0 } text)
        {
            return null;
        }

        var segments = new List<JsonPathSegment>();
        foreach (var part in text.Split('.'))
        {
            // A name, an index or both: "items", "[0]", "items[0][1]".
            var match = Regex.Match(part, @"^([^\[\]""']*)((?:\[\d{1,9}\])*)$");
            var name = match.Groups[1].Value;
            var indexes = match.Groups[2].Value;
            if (!match.Success || (name.Length == 0 && indexes.Length == 0) || (name.Length > 0 && name.All(char.IsAsciiDigit)))
            {
                return null;
            }

            if (name.Length > 0)
            {
                segments.Add(JsonPathSegment.Of(name));
            }

            segments.AddRange(Regex.Matches(indexes, @"\d+").Select(index => JsonPathSegment.Of(int.Parse(index.Value, System.Globalization.CultureInfo.InvariantCulture))));
        }

        return new JsonPath(segments);
    }

    /// <summary>Assertions on a subject: <c>pm.expect(subject).to.matcher(argument)</c>.</summary>
    private static Assertion? Matcher(
        Subject subject,
        string matcher,
        bool called,
        IReadOnlyList<Expression> arguments,
        Chain chain,
        Aliases aliases)
    {
        var argument = called && arguments.Count == 1 ? arguments[0] : null;

        if (chain.Negated)
        {
            return called || chain.OfLength ? null : NegatedMatcher(subject, matcher);
        }

        if (Comparisons.TryGetValue(matcher, out var comparison) && argument is not null)
        {
            return Compared(subject, comparison, argument, chain, aliases);
        }

        // Chai's "length" only changes the comparisons; with any other matcher the meaning would change.
        if (chain.OfLength)
        {
            return null;
        }

        switch (matcher)
        {
            case "eql" or "equal" or "eqls" or "equals" when argument is not null:
                // A variable that the same script changes has another value than when the request was sent.
                if (VariableRules.GetCall(argument) is { } variable)
                {
                    return subject is Subject.Json compared && !aliases.ChangedVariables.Contains(variable)
                        ? new JsonEqualsVariable(compared.Path, variable)
                        : null;
                }

                return subject switch
                {
                    Subject.StatusCode => JsonLiteral.Integer(argument) is { } code ? new StatusEquals(code) : null,
                    Subject.Text => JsonLiteral.String(argument) is { } text ? new TextEquals(text) : null,
                    Subject.Header header => JsonLiteral.String(argument) is { } value ? new HeaderEquals(header.Name, value) : null,
                    Subject.JsonLength length => JsonLiteral.Integer(argument) is >= 0 and var n ? new JsonLength(length.Path, n) : null,
                    Subject.Json json => JsonLiteral.ToJson(argument) is { } expected ? new JsonEquals(json.Path, expected) : null,
                    _ => null,
                };

            case "include" or "includes" or "contain" or "contains" when argument is not null:
                return subject switch
                {
                    Subject.Text => JsonLiteral.String(argument) is { } text ? new TextContains(text) : null,
                    Subject.Header header => JsonLiteral.String(argument) is { } value ? new HeaderContains(header.Name, value) : null,
                    _ => null,
                };

            case "oneOf" when argument is ArrayExpression list:
                var codes = list.Elements.Select(e => e is null ? null : JsonLiteral.Integer(e)).ToList();
                return subject is Subject.StatusCode && codes.Count > 0 && codes.All(c => c is not null)
                    ? new StatusOneOf([.. codes.Select(c => c!.Value)])
                    : null;

            case "exist" when !called:
                return subject switch
                {
                    Subject.Json json => new JsonPresent(json.Path, Presence.Exists),
                    Subject.Header header => new HeaderExists(header.Name),
                    _ => null,
                };

            case "a" or "an" when argument is not null:
                return subject is Subject.Json typed && JsonLiteral.String(argument) is { } type && JsonTypes.Contains(type)
                    ? new JsonIsType(typed.Path, type)
                    : null;

            case "property" when argument is not null:
                return subject is Subject.Json owner && JsonLiteral.String(argument) is { } property
                    ? new JsonHasProperty(owner.Path, property)
                    : null;

            case "lengthOf" or "length" when argument is not null:
                return subject is Subject.Json counted && JsonLiteral.Integer(argument) is >= 0 and var count
                    ? new JsonLength(counted.Path, count)
                    : null;

            case "true" or "false" or "null" when !called:
                return subject switch
                {
                    Subject.Json constant => new JsonEquals(constant.Path, matcher),
                    Subject.Condition condition when matcher == "true" => condition.Assertion,
                    _ => null,
                };

            default:
                return null;
        }
    }

    /// <summary>
    /// The few negated assertions that say a value is there: <c>to.not.be.null</c>, <c>to.not.be.undefined</c>
    /// and <c>to.not.be.empty</c>. Any other negation is not converted.
    /// </summary>
    private static Assertion? NegatedMatcher(Subject subject, string matcher) => (subject, matcher) switch
    {
        (Subject.Json json, "null") => new JsonPresent(json.Path, Presence.NotNull),
        (Subject.Json json, "undefined") => new JsonPresent(json.Path, Presence.Defined),
        (Subject.Json json, "empty") => new JsonNotEmpty(json.Path),

        // pm.response.headers.get("X") is undefined when the header is missing.
        (Subject.Header header, "undefined") => new HeaderExists(header.Name),
        _ => null,
    };

    /// <summary>A number comparison: on the response time, a JSON number or a length.</summary>
    private static Assertion? Compared(Subject subject, Comparison comparison, Expression argument, Chain chain, Aliases aliases)
    {
        var number = JsonLiteral.Number(argument);

        return (subject, chain.OfLength) switch
        {
            // Only "below" for the time: "at most" is another limit, and nobody asks for a slow response.
            (Subject.ResponseTime, false) when comparison == Comparison.Below => number is { } ms
                ? new ResponseTimeBelow(ms)
                : aliases.NumberVariable(argument) is { } limit ? new ResponseTimeBelowVariable(limit) : null,
            (Subject.Json json, false) when number is { } value => new JsonCompare(json.Path, comparison, value),
            (Subject.Json json, true) when number is { } length => new JsonLengthCompare(json.Path, comparison, length),
            (Subject.JsonLength counted, false) when number is { } length => new JsonLengthCompare(counted.Path, comparison, length),
            _ => null,
        };
    }

    /// <summary>What an expression refers to in the response, or <see langword="null"/>.</summary>
    private static Subject? SubjectOf(Expression expression, Aliases aliases)
    {
        // pm.response.code, responseCode.code (legacy)
        if (IsMemberOf(expression, IsPmResponse, "code") || IsMember(expression, "responseCode", "code"))
        {
            return new Subject.StatusCode();
        }

        // pm.response.responseTime, responseTime (legacy)
        if (IsMemberOf(expression, IsPmResponse, "responseTime") || expression is Identifier { Name: "responseTime" })
        {
            return new Subject.ResponseTime();
        }

        // pm.response.text(), responseBody (legacy)
        if (expression is Identifier { Name: "responseBody" }
            || expression is CallExpression { Arguments.Count: 0, Callee: var text } && IsMemberOf(text, IsPmResponse, "text"))
        {
            return new Subject.Text();
        }

        if (HeaderName(expression) is { } name)
        {
            return new Subject.Header(name);
        }

        // json.items.length: the length of an array or string.
        if (expression is MemberExpression { Computed: false, Property: Identifier { Name: "length" } } lengthOf
            && JsonPathOf(lengthOf.Object, aliases) is { } lengthPath)
        {
            return new Subject.JsonLength(lengthPath);
        }

        if (JsonPathOf(expression, aliases) is { } path)
        {
            return new Subject.Json(path);
        }

        // pm.expect(responseCode.code === 200).to.be.true
        return FromCondition(expression, aliases) is { } assertion ? new Subject.Condition(assertion) : null;
    }

    /// <summary>The header name in pm.response.headers.get("X") or postman.getResponseHeader("X") (legacy).</summary>
    private static string? HeaderName(Expression expression) =>
        expression is CallExpression { Arguments.Count: 1 } call
        && (IsMemberOf(call.Callee, e => IsMemberOf(e, IsPmResponse, "headers"), "get")
            || IsMember(call.Callee, "postman", "getResponseHeader"))
            ? JsonLiteral.String(call.Arguments[0])
            : null;

    /// <summary>pm.response.json() or JSON.parse(responseBody).</summary>
    private static bool IsJsonOfResponse(Expression expression) =>
        expression is CallExpression call
        && ((call.Arguments.Count == 0 && IsMemberOf(call.Callee, IsPmResponse, "json"))
            || (call.Arguments.Count == 1 && IsMember(call.Callee, "JSON", "parse") && call.Arguments[0] is Identifier { Name: "responseBody" }));

    private static bool IsPmResponse(Expression expression) => IsMember(expression, "pm", "response");

    /// <summary>Whether <paramref name="expression"/> is <c>name.property</c>.</summary>
    private static bool IsMember(Expression expression, string name, string property) =>
        IsMemberOf(expression, e => e is Identifier identifier && identifier.Name == name, property);

    /// <summary>Whether <paramref name="expression"/> is <c>x.property</c> where <paramref name="isObject"/> is true for x.</summary>
    private static bool IsMemberOf(Expression expression, Func<Expression, bool> isObject, string property) =>
        expression is MemberExpression { Computed: false, Property: Identifier name } member
        && name.Name == property
        && isObject(member.Object);

    /// <summary>What a <c>pm.expect</c> subject refers to.</summary>
    private abstract record Subject
    {
        public sealed record StatusCode : Subject;

        public sealed record ResponseTime : Subject;

        public sealed record Text : Subject;

        public sealed record Header(string Name) : Subject;

        public sealed record Json(JsonPath Path) : Subject;

        public sealed record JsonLength(JsonPath Path) : Subject;

        /// <summary>A condition such as <c>responseCode.code === 200</c>, checked with <c>.to.be.true</c>.</summary>
        public sealed record Condition(Assertion Assertion) : Subject;
    }
}

/// <summary>
/// Local variables that hold the parsed response or part of it, such as "json" in
/// <c>const json = pm.response.json();</c>, or a Postman variable as a number, such as "max" in
/// <c>const max = Number(pm.variables.get("max"));</c>. A scope can be copied for the body of a <c>pm.test</c>.
/// </summary>
internal sealed class Aliases
{
    private readonly Dictionary<string, JsonPath> _paths;
    private readonly Dictionary<string, string> _numbers;

    /// <param name="changedVariables">Postman variables that the script sets.</param>
    public Aliases(IReadOnlySet<string>? changedVariables = null)
        : this(
            new Dictionary<string, JsonPath>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal),
            changedVariables ?? new HashSet<string>())
    {
    }

    private Aliases(Dictionary<string, JsonPath> paths, Dictionary<string, string> numbers, IReadOnlySet<string> changedVariables)
    {
        _paths = paths;
        _numbers = numbers;
        ChangedVariables = changedVariables;
    }

    /// <summary>Postman variables that the script sets. A check against one of them is not converted.</summary>
    public IReadOnlySet<string> ChangedVariables { get; }

    public bool TryGet(string name, out JsonPath path) => _paths.TryGetValue(name, out path!);

    public void Add(string name, JsonPath path) => _paths[name] = path;

    /// <summary>A copy, so declarations inside a function do not leak out of it.</summary>
    public Aliases Copy() => new(
        new Dictionary<string, JsonPath>(_paths, StringComparer.Ordinal),
        new Dictionary<string, string>(_numbers, StringComparer.Ordinal),
        ChangedVariables);

    /// <summary>
    /// The Postman variable in <c>Number(pm.variables.get("max"))</c>, or in a local constant with that value,
    /// or <see langword="null"/>. A variable that the script sets has another value than when the request was sent.
    /// </summary>
    public string? NumberVariable(Expression expression) => expression switch
    {
        Identifier id => _numbers.GetValueOrDefault(id.Name),
        CallExpression { Callee: Identifier { Name: "Number" }, Arguments.Count: 1 } number
            when VariableRules.GetCall(number.Arguments[0]) is { } variable && !ChangedVariables.Contains(variable) => variable,
        _ => null,
    };

    /// <summary>
    /// Registers the variables of <c>const json = pm.response.json();</c>. Returns false, and registers
    /// nothing, unless every variable in the declaration is of a kind that this class knows.
    /// </summary>
    public bool TryDeclare(Statement statement)
    {
        if (statement is not VariableDeclaration declaration)
        {
            return false;
        }

        // A number must be const: a limit that is changed later would give a check with the wrong value.
        if (declaration is { Kind: VariableDeclarationKind.Const, Declarations: [{ Id: Identifier constant, Init: { } value }] }
            && NumberVariable(value) is { } variable)
        {
            _numbers[constant.Name] = variable;
            return true;
        }

        var found = new List<(string Name, JsonPath Path)>();
        foreach (var declarator in declaration.Declarations)
        {
            if (declarator.Id is not Identifier id || declarator.Init is null
                || AssertionRules.JsonPathOf(declarator.Init, this) is not { } path)
            {
                return false;
            }

            found.Add((id.Name, path));
        }

        foreach (var (name, path) in found)
        {
            Add(name, path);
        }

        return found.Count > 0;
    }
}
