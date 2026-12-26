using Acornima;
using Acornima.Ast;

namespace ApiTestConverter.Core.Rules;

/// <summary>A variable that a test script saves from the JSON response.</summary>
/// <param name="Name">Name of the variable, for example "createdTicketId".</param>
/// <param name="Path">Path to the value in the response, for example "id".</param>
public sealed record SavedVariable(string Name, JsonPath Path);

/// <summary>
/// Recognizes how Postman scripts read and write variables, for example
/// <c>pm.collectionVariables.set("id", json.id)</c> and <c>pm.variables.get("id")</c>.
/// </summary>
internal static class VariableRules
{
    /// <summary>The variable and the value in a call that sets a variable, or <see langword="null"/>.</summary>
    public static (string Name, Expression Value)? SetCall(Node node) =>
        node is CallExpression { Arguments.Count: 2 } call
        && (IsScopeMethod(call.Callee, "set") || IsLegacyMethod(call.Callee, "setEnvironmentVariable", "setGlobalVariable"))
        && JsonLiteral.String(call.Arguments[0]) is { } name
            ? (name, call.Arguments[1])
            : null;

    /// <summary>The variable in a call that reads a variable, or <see langword="null"/>.</summary>
    public static string? GetCall(Expression expression) =>
        expression is CallExpression { Arguments.Count: 1 } call
        && (IsScopeMethod(call.Callee, "get") || IsLegacyMethod(call.Callee, "getEnvironmentVariable", "getGlobalVariable"))
            ? JsonLiteral.String(call.Arguments[0])
            : null;

    /// <summary>A statement that saves a value from the JSON response, or <see langword="null"/>.</summary>
    public static SavedVariable? SavedBy(Statement statement, Aliases aliases) =>
        statement is ExpressionStatement { Expression: var expression }
        && SetCall(expression) is { } set
        && AssertionRules.JsonPathOf(set.Value, aliases) is { } path
            ? new SavedVariable(set.Name, path)
            : null;

    /// <summary>
    /// All variables that a test script saves from the JSON response, also inside a <c>pm.test</c> or an <c>if</c>.
    /// If a variable is set several times, the last one counts, as when the script runs.
    /// </summary>
    public static IReadOnlyList<SavedVariable> SavedFromResponse(string? script)
    {
        if (Parse(script) is not { } ast)
        {
            return [];
        }

        var aliases = new Aliases();
        var saved = new Dictionary<string, SavedVariable>(StringComparer.Ordinal);

        foreach (var node in SelfAndDescendants(ast))
        {
            if (node is VariableDeclaration declaration)
            {
                aliases.TryDeclare(declaration);
            }
            else if (SetCall(node) is { } set)
            {
                saved.Remove(set.Name);
                if (AssertionRules.JsonPathOf(set.Value, aliases) is { } path)
                {
                    saved[set.Name] = new SavedVariable(set.Name, path);
                }
            }
        }

        return [.. saved.Values];
    }

    /// <summary>
    /// Variables that a script reads as JSON, as in <c>JSON.parse(pm.collectionVariables.get("schema"))</c>,
    /// with the scope: collectionVariables, environment, globals or variables.
    /// </summary>
    public static IReadOnlyList<(string Scope, string Name)> ParsedAsJson(string? script) =>
        Parse(script) is { } ast
            ? SelfAndDescendants(ast)
                .Select(node => node is CallExpression { Arguments: [CallExpression read] } parse
                    && parse.Callee is MemberExpression { Computed: false, Object: Identifier { Name: "JSON" }, Property: Identifier { Name: "parse" } }
                    && GetCall(read) is { } name
                        ? (Scope(read.Callee), name)
                        : default)
                .Where(found => found.name is not null)
                .Select(found => (found.Item1, found.name!))
                .Distinct()
                .ToList()
            : [];

    private static string Scope(Expression callee) => callee switch
    {
        MemberExpression { Object: MemberExpression { Property: Identifier scope } } => scope.Name,
        MemberExpression { Property: Identifier { Name: "getGlobalVariable" } } => "globals",
        _ => "environment",
    };

    /// <summary>
    /// Names of the variables that a script reads with <c>get</c> or <c>has</c>, also the legacy <c>environment.x</c>.
    /// <paramref name="unknown"/> is true if the script may read a variable whose name is not a constant,
    /// as in <c>pm.environment.get(name)</c> or <c>pm.environment.toObject()</c>.
    /// </summary>
    public static HashSet<string> ReadIn(string? script, out bool unknown)
    {
        var read = new HashSet<string>(StringComparer.Ordinal);
        unknown = false;
        if (string.IsNullOrWhiteSpace(script))
        {
            return read;
        }

        if (Parse(script) is not { } ast)
        {
            unknown = true;
            return read;
        }

        foreach (var node in SelfAndDescendants(ast))
        {
            switch (node)
            {
                case CallExpression { Callee: var callee } call
                    when IsScopeMethod(callee, "get") || IsScopeMethod(callee, "has")
                        || IsLegacyMethod(callee, "getEnvironmentVariable", "getGlobalVariable"):
                    if (call.Arguments.Count > 0 && JsonLiteral.String(call.Arguments[0]) is { } name)
                    {
                        read.Add(name);
                    }
                    else
                    {
                        unknown = true;
                    }

                    break;

                case CallExpression { Callee: var all } when IsScopeMethod(all, "toObject"):
                    unknown = true;
                    break;

                // environment.x and globals["x"] (legacy)
                case MemberExpression { Object: Identifier { Name: "environment" or "globals" } } legacy:
                    if (legacy is { Computed: false, Property: Identifier property })
                    {
                        read.Add(property.Name);
                    }
                    else if (legacy.Computed && legacy.Property is StringLiteral key)
                    {
                        read.Add(key.Value);
                    }
                    else
                    {
                        unknown = true;
                    }

                    break;
            }
        }

        return read;
    }

    /// <summary>Names of all variables that are set anywhere in <paramref name="ast"/>.</summary>
    public static HashSet<string> ChangedIn(Node ast) =>
        SelfAndDescendants(ast)
            .Select(SetCall)
            .Where(set => set is not null)
            .Select(set => set!.Value.Name)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Names of all variables that are set anywhere in <paramref name="script"/>.</summary>
    public static HashSet<string> ChangedIn(string? script) => Parse(script) is { } ast ? ChangedIn(ast) : [];

    /// <summary>The syntax tree, or <see langword="null"/> if there is no script or it is not valid JavaScript.</summary>
    public static Script? Parse(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return null;
        }

        try
        {
            return new Parser().ParseScript(script);
        }
        catch (ParseErrorException)
        {
            return null;
        }
    }

    /// <summary>All nodes in source order.</summary>
    public static IEnumerable<Node> SelfAndDescendants(Node node)
    {
        yield return node;
        foreach (var child in node.ChildNodes)
        {
            foreach (var descendant in SelfAndDescendants(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>pm.collectionVariables.set, pm.environment.get and so on.</summary>
    private static bool IsScopeMethod(Expression callee, string method) =>
        callee is MemberExpression
        {
            Computed: false,
            Property: Identifier name,
            Object: MemberExpression
            {
                Computed: false,
                Object: Identifier { Name: "pm" },
                Property: Identifier { Name: "collectionVariables" or "environment" or "globals" or "variables" },
            },
        }
        && name.Name == method;

    /// <summary>postman.setEnvironmentVariable and so on (legacy).</summary>
    private static bool IsLegacyMethod(Expression callee, params string[] methods) =>
        callee is MemberExpression { Computed: false, Object: Identifier { Name: "postman" }, Property: Identifier name }
        && methods.Contains(name.Name);
}
