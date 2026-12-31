using System.Text;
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
            return new ScriptConversion([], script.Trim(), [], []);
        }

        var aliases = new Aliases(VariableRules.ChangedIn(ast));
        var checks = new List<Check>();
        var aliasDeclarations = new List<Statement>();
        var remaining = new List<Statement>();
        var handled = new List<HandledStatement>();
        var unconvertedChecks = new List<UnconvertedCheck>();
        var functions = UnconvertedReason.FunctionsIn(ast);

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
            else if (CheckOf(script, statement, aliases, handledVariables) is { } check)
            {
                checks.Add(check.Check);
                handled.AddRange(check.Handled);
            }
            else if (statement is IfStatement conditional && ChecksUnderIf(script, conditional, aliases, handledVariables, null) is { } under)
            {
                checks.AddRange(under.Checks);
                handled.AddRange(under.Handled);
            }
            else
            {
                remaining.Add(statement);
                unconvertedChecks.AddRange(UnconvertedIn(statement, functions));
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
    /// <param name="script">What the rules did not convert.</param>
    /// <param name="converted">Names of converted checks. A name is removed when its check is found, because two checks may share a name.</param>
    internal static (string? Source, IReadOnlyList<UnconvertedCheck> Checks) Without(string? script, List<string> converted)
    {
        if (VariableRules.Parse(script) is not { } ast)
        {
            return (string.IsNullOrWhiteSpace(script) ? null : script, []);
        }

        var functions = UnconvertedReason.FunctionsIn(ast);
        var kept = new List<Statement>();
        var unconverted = new List<UnconvertedCheck>();

        foreach (var statement in ast.Body)
        {
            var checks = UnconvertedIn(statement, functions);
            var left = checks.Where(check => check.Name is null || !converted.Remove(check.Name)).ToList();
            unconverted.AddRange(left);

            if (checks.Count == 0 || left.Count > 0)
            {
                kept.Add(statement);
            }
        }

        return kept.All(IsDeclaration)
            ? (null, [])
            : (string.Join("\n\n", kept.Select(statement => Source(script!, statement))), unconverted);
    }

    /// <summary>
    /// Names of all checks in a script, converted or not, also inside an <c>if</c> or a loop.
    /// A name that is not a constant is left out.
    /// </summary>
    internal static IReadOnlyList<string> CheckNames(string? script) =>
        VariableRules.Parse(script) is { } ast ? CheckNodes(ast).Select(NameOf).OfType<string>().ToList() : [];

    /// <summary>
    /// Why the parts of <paramref name="script"/> that are not checks were not converted. Empty if there are no
    /// such parts. Declarations do not count: they do nothing by themselves.
    /// </summary>
    internal static IReadOnlyList<string> ReasonsOutsideChecks(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return [];
        }

        if (VariableRules.Parse(script) is not { } ast)
        {
            return [UnconvertedReason.InvalidScript];
        }

        var functions = UnconvertedReason.FunctionsIn(ast);
        return ast.Body
            .Where(statement => !IsDeclaration(statement) && !CheckNodes(statement).Any())
            .SelectMany(statement => UnconvertedReason.Of(statement, functions))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The checks in a statement that was not converted: the statement itself, or those inside an <c>if</c> or a loop.</summary>
    private static List<UnconvertedCheck> UnconvertedIn(Statement statement, IReadOnlySet<string> functions) =>
        CheckNodes(statement)
            .Select(check => new UnconvertedCheck(NameOf(check), string.Join(", ", UnconvertedReason.Of(statement, functions))))
            .ToList();

    /// <summary>All <c>pm.test(...)</c> and <c>tests["..."] = ...</c> in a piece of script.</summary>
    private static IEnumerable<Node> CheckNodes(Node code) =>
        VariableRules.SelfAndDescendants(code).Where(node => node
            is CallExpression { Callee: MemberExpression { Object: Identifier { Name: "pm" }, Property: Identifier { Name: "test" } } }
            or AssignmentExpression { Left: MemberExpression { Object: Identifier { Name: "tests" } } });

    /// <summary>The name of a check from <see cref="CheckNodes"/>, or <see langword="null"/> if it is not a constant.</summary>
    private static string? NameOf(Node check) => check switch
    {
        CallExpression { Arguments.Count: > 0 } test => JsonLiteral.String(test.Arguments[0]),
        AssignmentExpression { Left: MemberExpression { Computed: true, Property: StringLiteral name } } => name.Value,
        _ => null,
    };

    private static bool IsDeclaration(Statement statement) =>
        statement is VariableDeclaration or FunctionDeclaration or EmptyStatement;

    /// <summary>
    /// <c>pm.test("name", function () { ... })</c> or <c>tests["name"] = condition;</c>, with the statements in it
    /// that save a variable which the generated project saves in another way.
    /// </summary>
    private static (Check Check, IReadOnlyList<HandledStatement> Handled)? CheckOf(
        string script,
        Statement statement,
        Aliases aliases,
        IReadOnlySet<string>? handledVariables)
    {
        if (statement is not ExpressionStatement { Expression: var expression })
        {
            return null;
        }

        // pm.test("name", function () { ... }) or pm.test("name", () => ...)
        if (expression is CallExpression { Arguments.Count: 2 } test
            && test.Callee is MemberExpression { Computed: false, Object: Identifier { Name: "pm" }, Property: Identifier { Name: "test" } }
            && CheckName(test.Arguments[0], aliases) is var (name, hasVariables))
        {
            var handled = new List<HandledStatement>();
            var assertions = test.Arguments[1] switch
            {
                FunctionExpression function => Assertions(script, function.Body.Body, aliases.Copy(), handledVariables, handled),
                ArrowFunctionExpression { Body: BlockStatement block } => Assertions(script, block.Body, aliases.Copy(), handledVariables, handled),
                ArrowFunctionExpression { Body: Expression single } =>
                    AssertionRules.FromExpectation(single, aliases) is { } found ? [.. found] : null,
                _ => null,
            };

            // A test that only saves a variable fails in Postman only if the body is not JSON.
            if (assertions is { Count: 0 } && handled.Count > 0)
            {
                assertions = [new BodyIsJson()];
            }

            return assertions is { Count: > 0 } ? (new Check(name, assertions, hasVariables), handled) : null;
        }

        // tests["name"] = condition;  (legacy syntax)
        if (expression is AssignmentExpression
            {
                Operator: Operator.Assignment,
                Left: MemberExpression { Computed: true, Object: Identifier { Name: "tests" }, Property: StringLiteral legacyName },
            } assignment)
        {
            return AssertionRules.FromCondition(assignment.Right, aliases) is { } assertion
                ? (new Check(legacyName.Value, [assertion]), [])
                : null;
        }

        return null;
    }

    /// <summary>
    /// The checks in an <c>if</c>, each with the condition under which it runs: the condition for the first branch,
    /// its opposite for <c>else</c>, joined with the conditions of the <c>if</c> statements around it.
    /// <see langword="null"/> unless the condition and every statement in the branches are converted, so an
    /// <c>if</c> is converted whole or not at all, as a check is.
    /// </summary>
    /// <remarks>
    /// A variable saved in a branch is saved by the generated project whatever the condition is.
    /// </remarks>
    private static (List<Check> Checks, List<HandledStatement> Handled)? ChecksUnderIf(
        string script,
        IfStatement statement,
        Aliases aliases,
        IReadOnlySet<string>? handledVariables,
        Condition? outer)
    {
        if (AssertionRules.ConditionOf(statement.Test, aliases) is not { } condition)
        {
            return null;
        }

        var checks = new List<Check>();
        var handled = new List<HandledStatement>();
        var branches = new (Statement? Branch, Condition When)[] { (statement.Consequent, condition), (statement.Alternate, new Not(condition)) };

        foreach (var (branch, when) in branches)
        {
            if (branch is null)
            {
                continue;
            }

            var combined = outer is null ? when : new All([outer, when]);
            var local = aliases.Copy();
            IEnumerable<Statement> body = branch is BlockStatement block ? block.Body : [branch];

            foreach (var inner in body)
            {
                if (inner is EmptyStatement || local.TryDeclare(inner))
                {
                    continue;
                }

                if (VariableRules.SavedBy(inner, local) is { } saved && handledVariables?.Contains(saved.Name) == true)
                {
                    handled.Add(new HandledStatement(saved.Name, Source(script, inner)));
                }
                else if (CheckOf(script, inner, local, handledVariables) is { } check)
                {
                    checks.Add(check.Check with { When = combined });
                    handled.AddRange(check.Handled);
                }
                else if (inner is IfStatement nested && ChecksUnderIf(script, nested, local, handledVariables, combined) is { } found)
                {
                    checks.AddRange(found.Checks);
                    handled.AddRange(found.Handled);
                }
                else
                {
                    return null;
                }
            }
        }

        return checks.Count > 0 ? (checks, handled) : null;
    }

    /// <summary>
    /// The name of a check: a constant, or a template such as <c>`Faster than ${max} ms`</c> where every value is a
    /// Postman variable. Those are written as <c>{{max}}</c>, which the generated project replaces as Postman does.
    /// </summary>
    private static (string Name, bool HasVariables)? CheckName(Expression expression, Aliases aliases)
    {
        if (JsonLiteral.String(expression) is { } constant)
        {
            return (constant, false);
        }

        if (expression is not TemplateLiteral template)
        {
            return null;
        }

        var name = new StringBuilder();
        for (var i = 0; i < template.Quasis.Count; i++)
        {
            name.Append(template.Quasis[i].Value.Cooked);
            if (i < template.Expressions.Count)
            {
                var value = template.Expressions[i];
                var variable = aliases.NumberVariable(value)
                    ?? (VariableRules.GetCall(value) is { } read && !aliases.ChangedVariables.Contains(read) ? read : null);
                if (variable is null)
                {
                    return null;
                }

                name.Append("{{").Append(variable).Append("}}");
            }
        }

        return (name.ToString(), template.Expressions.Count > 0);
    }

    /// <summary>The assertions in the body of a <c>pm.test</c>, or <see langword="null"/> if any statement is not recognized.</summary>
    /// <remarks>
    /// Saving a variable is not a check. When the generated project saves the variable in another way, the statement
    /// is added to <paramref name="handled"/> and the check can still be converted. One difference remains: in Postman,
    /// a failed assertion before the statement stops the test function, so the variable is not saved.
    /// </remarks>
    private static List<Assertion>? Assertions(
        string script,
        IEnumerable<Statement> body,
        Aliases aliases,
        IReadOnlySet<string>? handledVariables,
        List<HandledStatement> handled)
    {
        var assertions = new List<Assertion>();

        foreach (var statement in body)
        {
            if (statement is EmptyStatement || aliases.TryDeclare(statement))
            {
                continue;
            }

            if (VariableRules.SavedBy(statement, aliases) is { } saved && handledVariables?.Contains(saved.Name) == true)
            {
                handled.Add(new HandledStatement(saved.Name, Source(script, statement)));
                continue;
            }

            if (statement is not ExpressionStatement { Expression: var expression }
                || AssertionRules.FromExpectation(expression, aliases) is not { } found)
            {
                return null;
            }

            assertions.AddRange(found);
        }

        return assertions;
    }

    private static string Source(string script, Node node) => script[node.Start..node.End];
}
