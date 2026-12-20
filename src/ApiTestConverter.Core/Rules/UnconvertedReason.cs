using Acornima;
using Acornima.Ast;

namespace ApiTestConverter.Core.Rules;

/// <summary>
/// Says why the rules did not convert a piece of script, in words that can be shown in a report.
/// The text never contains code from the script, because that can hold secrets and test data.
/// </summary>
internal static class UnconvertedReason
{
    public const string Unknown = "Not recognized by the rules";
    public const string InvalidScript = "Not valid JavaScript";

    private static readonly string[] Libraries = ["_", "cheerio", "CryptoJS", "moment", "require", "xml2Json", "tv4", "Ajv"];

    private static readonly string[] ListMethods = ["forEach", "every", "some", "map", "filter", "find", "reduce"];

    /// <summary>Names of all functions that are declared in a script.</summary>
    public static HashSet<string> FunctionsIn(Node ast) =>
        VariableRules.SelfAndDescendants(ast)
            .Select(node => node switch
            {
                FunctionDeclaration { Id: { } id } => id.Name,
                VariableDeclarator { Id: Identifier id, Init: FunctionExpression or ArrowFunctionExpression } => id.Name,
                _ => null,
            })
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>What in <paramref name="code"/> the rules do not handle.</summary>
    /// <param name="code">The statement that was not converted.</param>
    /// <param name="functions">Functions that the script declares, from <see cref="FunctionsIn"/>.</param>
    public static IReadOnlyList<string> Of(Node code, IReadOnlySet<string> functions)
    {
        var reasons = VariableRules.SelfAndDescendants(code)
            .Select(node => ReasonFor(node, functions))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return reasons.Count == 0 ? [Unknown] : reasons;
    }

    private static string? ReasonFor(Node node, IReadOnlySet<string> functions) => node switch
    {
        MemberExpression { Property: Identifier { Name: "jsonSchema" } } => "JSON schema validation",
        MemberExpression { Property: Identifier { Name: "sendRequest" } } => "Sends its own request",
        MemberExpression { Property: Identifier { Name: "setNextRequest" } } => "Controls the run order",
        Identifier { Name: var name } when Libraries.Contains(name) => "JavaScript library",
        ForStatement or ForInStatement or ForOfStatement or WhileStatement or DoWhileStatement => "Loop",
        CallExpression { Callee: MemberExpression { Property: Identifier { Name: var method } } } when ListMethods.Contains(method) => "Loop",
        IfStatement or ConditionalExpression or SwitchStatement => "Condition (if)",
        CallExpression { Callee: Identifier { Name: var function } } when functions.Contains(function) => "Function in the script",
        _ when VariableRules.SetCall(node) is not null => "Saves a variable",
        _ => null,
    };
}
