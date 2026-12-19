using Acornima;
using Acornima.Ast;

namespace ApiTestConverter.Core.Rules;

/// <summary>
/// Converts a Postman test script with rules: each <c>pm.test</c> (and legacy <c>tests["..."]</c>)
/// becomes a <see cref="Check"/> if every statement in it is recognized.
/// </summary>
/// <remarks>
/// A check is converted whole or not at all. A check that is only partly converted would pass
/// without testing everything that the Postman test tested. What is not converted is kept as
/// source text, so it can become a TODO or be given to the AI.
/// </remarks>
public static class ScriptConverter
{
    /// <summary>Converts <paramref name="script"/>.</summary>
    /// <param name="script">The test script, or <see langword="null"/> if there is none.</param>
    /// <param name="handledVariables">
    /// Variables that the generated project sets in another way, such as the Bearer token.
    /// Statements that save them are not kept as TODO.
    /// </param>
    public static ScriptConversion Convert(string? script, IReadOnlySet<string>? handledVariables = null)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return ScriptConversion.Empty;
        }

        if (VariableRules.Parse(script) is not { } ast)
        {
            // Not valid JavaScript: keep it all.
            return new ScriptConversion([], script.Trim(), 0, []);
        }

        var aliases = new Aliases(VariableRules.ChangedIn(ast));
        var checks = new List<Check>();
        var aliasDeclarations = new List<Statement>();
        var remaining = new List<Statement>();
        var handled = new List<HandledStatement>();
        var unconvertedChecks = 0;

        foreach (var statement in ast.Body)
        {
            if (statement is EmptyStatement)
            {
                continue;
            }

            if (aliases.TryDeclare(statement))
            {
                aliasDeclarations.Add(statement);
            }
            else if (VariableRules.SavedBy(statement, aliases) is { } saved && handledVariables?.Contains(saved.Name) == true)
            {
                handled.Add(new HandledStatement(saved.Name, Source(script, statement)));
            }
            else if (CheckOf(statement, aliases) is { } check)
            {
                checks.Add(check);
            }
            else
            {
                remaining.Add(statement);
                if (LooksLikeCheck(statement))
                {
                    unconvertedChecks++;
                }
            }
        }

        // The remaining statements may use "json" and similar, so their declarations are kept with them.
        var remainingSource = remaining.Count == 0
            ? null
            : string.Join("\n\n", aliasDeclarations.Concat(remaining).OrderBy(s => s.Start).Select(s => Source(script, s)));

        return new ScriptConversion(checks, remainingSource, unconvertedChecks, handled);
    }

    /// <summary>
    /// What is left of a script when the checks in <paramref name="converted"/> are done in another way.
    /// Declarations are kept only if something else is left that can use them.
    /// </summary>
    internal static (string? Source, int CheckCount) Without(string? script, IReadOnlySet<string> converted)
    {
        if (VariableRules.Parse(script) is not { } ast)
        {
            return (string.IsNullOrWhiteSpace(script) ? null : script, 0);
        }

        var kept = new List<Statement>();
        foreach (var statement in ast.Body)
        {
            var names = CheckNames(statement);
            if (names.Count == 0 || !names.All(converted.Contains))
            {
                kept.Add(statement);
            }
        }

        return kept.All(statement => statement is VariableDeclaration or FunctionDeclaration or EmptyStatement)
            ? (null, 0)
            : (string.Join("\n\n", kept.Select(statement => Source(script!, statement))), kept.Count(LooksLikeCheck));
    }

    /// <summary>
    /// Names of all checks in a script, converted or not, also inside an <c>if</c> or a loop.
    /// A name that is not a constant is left out.
    /// </summary>
    internal static IReadOnlyList<string> CheckNames(string? script) =>
        VariableRules.Parse(script) is { } ast ? CheckNames(ast) : [];

    private static List<string> CheckNames(Node ast) =>
        VariableRules.SelfAndDescendants(ast)
            .OfType<Statement>()
            .Where(LooksLikeCheck)
            .Select(statement => ((ExpressionStatement)statement).Expression switch
            {
                CallExpression { Arguments.Count: > 0 } test => JsonLiteral.String(test.Arguments[0]),
                AssignmentExpression { Left: MemberExpression { Computed: true, Property: StringLiteral name } } => name.Value,
                _ => null,
            })
            .OfType<string>()
            .ToList();

    /// <summary><c>pm.test("name", function () { ... })</c> or <c>tests["name"] = condition;</c>.</summary>
    private static Check? CheckOf(Statement statement, Aliases aliases)
    {
        if (statement is not ExpressionStatement { Expression: var expression })
        {
            return null;
        }

        // pm.test("name", function () { ... }) or pm.test("name", () => ...)
        if (expression is CallExpression { Arguments.Count: 2 } test
            && test.Callee is MemberExpression { Computed: false, Object: Identifier { Name: "pm" }, Property: Identifier { Name: "test" } }
            && JsonLiteral.String(test.Arguments[0]) is { } name)
        {
            var assertions = test.Arguments[1] switch
            {
                FunctionExpression function => Assertions(function.Body.Body, aliases.Copy()),
                ArrowFunctionExpression { Body: BlockStatement block } => Assertions(block.Body, aliases.Copy()),
                ArrowFunctionExpression { Body: Expression single } =>
                    AssertionRules.FromExpectation(single, aliases) is { } assertion ? [assertion] : null,
                _ => null,
            };

            return assertions is { Count: > 0 } ? new Check(name, assertions) : null;
        }

        // tests["name"] = condition;  (legacy syntax)
        if (expression is AssignmentExpression
            {
                Operator: Operator.Assignment,
                Left: MemberExpression { Computed: true, Object: Identifier { Name: "tests" }, Property: StringLiteral legacyName },
            } assignment)
        {
            return AssertionRules.FromCondition(assignment.Right, aliases) is { } assertion
                ? new Check(legacyName.Value, [assertion])
                : null;
        }

        return null;
    }

    /// <summary>The assertions in the body of a <c>pm.test</c>, or <see langword="null"/> if any statement is not recognized.</summary>
    private static List<Assertion>? Assertions(IEnumerable<Statement> body, Aliases aliases)
    {
        var assertions = new List<Assertion>();

        foreach (var statement in body)
        {
            if (statement is EmptyStatement || aliases.TryDeclare(statement))
            {
                continue;
            }

            if (statement is not ExpressionStatement { Expression: var expression }
                || AssertionRules.FromExpectation(expression, aliases) is not { } assertion)
            {
                return null;
            }

            assertions.Add(assertion);
        }

        return assertions;
    }

    /// <summary>Whether a statement that was not converted is a Postman check, for the statistics.</summary>
    private static bool LooksLikeCheck(Statement statement) =>
        statement is ExpressionStatement
        {
            Expression: CallExpression { Callee: MemberExpression { Object: Identifier { Name: "pm" }, Property: Identifier { Name: "test" } } }
                or AssignmentExpression { Left: MemberExpression { Object: Identifier { Name: "tests" } } },
        };

    private static string Source(string script, Node node) => script[node.Start..node.End];
}
