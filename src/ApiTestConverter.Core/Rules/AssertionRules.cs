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
    /// "not" is left out on purpose: a negated assertion is not converted.
    /// </summary>
    private static readonly HashSet<string> ChainWords =
        ["to", "be", "been", "is", "that", "which", "and", "has", "have", "with", "at", "of", "same", "but", "does", "still", "also", "a", "an"];

    private static readonly HashSet<string> JsonTypes = ["string", "number", "boolean", "object", "array", "null"];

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

        if (words.Count == 0 || words.Take(words.Count - 1).Any(w => !ChainWords.Contains(w)))
        {
            return null;
        }

        var matcher = words[^1];

        if (IsPmResponse(current))
        {
            return ResponseMatcher(matcher, called, arguments);
        }

        if (current is CallExpression { Arguments.Count: 1 } expect && IsMember(expect.Callee, "pm", "expect"))
        {
            return SubjectOf(expect.Arguments[0], aliases) is { } subject
                ? Matcher(subject, matcher, called, arguments, aliases)
                : null;
        }

        return null;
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
                return (SubjectOf(equality.Left, aliases) is { } left ? Matcher(left, "eql", true, [equality.Right], aliases) : null)
                    ?? (SubjectOf(equality.Right, aliases) is { } right ? Matcher(right, "eql", true, [equality.Left], aliases) : null);

            case BinaryExpression { Operator: Acornima.Operator.LessThan } less:
                return SubjectOf(less.Left, aliases) is { } subject ? Matcher(subject, "below", true, [less.Right], aliases) : null;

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

            case "ok" or "success" when !called:
                return new StatusIsSuccess();

            default:
                return null;
        }
    }

    /// <summary>Assertions on a subject: <c>pm.expect(subject).to.matcher(argument)</c>.</summary>
    private static Assertion? Matcher(
        Subject subject,
        string matcher,
        bool called,
        IReadOnlyList<Expression> arguments,
        Aliases aliases)
    {
        var argument = called && arguments.Count == 1 ? arguments[0] : null;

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

            case "below" or "lessThan" or "lt" when argument is not null:
                return (subject, JsonLiteral.Number(argument), aliases.NumberVariable(argument)) switch
                {
                    (Subject.ResponseTime, { } ms, _) => new ResponseTimeBelow(ms),
                    (Subject.ResponseTime, _, { } limit) => new ResponseTimeBelowVariable(limit),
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
