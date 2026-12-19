using Acornima;
using Acornima.Ast;

namespace ApiTestConverter.Core.Rules;

/// <summary>The result of converting a pre-request script.</summary>
/// <param name="Assignments">Variables to set before the request is sent, in source order.</param>
/// <param name="Remaining">Source that was not converted, or <see langword="null"/> if everything was converted.</param>
public sealed record PreRequestConversion(IReadOnlyList<VariableAssignment> Assignments, string? Remaining);

/// <summary>A variable that is set before the request: the parts are joined to one text.</summary>
public sealed record VariableAssignment(string Variable, IReadOnlyList<ValuePart> Parts);

/// <summary>A part of the value in a <see cref="VariableAssignment"/>.</summary>
public abstract record ValuePart;

/// <summary>Constant text.</summary>
public sealed record ConstantPart(string Text) : ValuePart;

/// <summary>The current time in milliseconds since 1970, as <c>Date.now()</c> gives.</summary>
public sealed record TimestampPart : ValuePart;

/// <summary>
/// Converts pre-request scripts that set variables (difficulty D2), such as
/// <c>pm.variables.set("title", "Demo ticket " + Date.now())</c>. Everything else is kept as source.
/// </summary>
public static class PreRequestConverter
{
    /// <summary>Converts <paramref name="script"/>.</summary>
    public static PreRequestConversion Convert(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return new PreRequestConversion([], null);
        }

        if (VariableRules.Parse(script) is not { } ast)
        {
            return new PreRequestConversion([], script.Trim());
        }

        var assignments = new List<VariableAssignment>();
        var remaining = new List<string>();

        foreach (var statement in ast.Body)
        {
            if (statement is EmptyStatement)
            {
                continue;
            }

            if (statement is ExpressionStatement { Expression: var expression }
                && VariableRules.SetCall(expression) is { } set
                && ValueOf(set.Value) is { } value)
            {
                assignments.Add(new VariableAssignment(set.Name, value.Parts));
            }
            else
            {
                remaining.Add(script[statement.Start..statement.End]);
            }
        }

        return new PreRequestConversion(assignments, remaining.Count == 0 ? null : string.Join("\n\n", remaining));
    }

    /// <summary>The parts of a value, and whether JavaScript would treat it as text.</summary>
    private static (IReadOnlyList<ValuePart> Parts, bool IsText)? ValueOf(Expression expression)
    {
        switch (expression)
        {
            case StringLiteral text:
                return ([new ConstantPart(text.Value)], true);

            case CallExpression
            {
                Arguments.Count: 0,
                Callee: MemberExpression { Computed: false, Object: Identifier { Name: "Date" }, Property: Identifier { Name: "now" } },
            }:
                return ([new TimestampPart()], false);

            case BinaryExpression { Operator: Operator.Addition } addition
                when ValueOf(addition.Left) is { } left && ValueOf(addition.Right) is { } right:
                // "a" + 1 joins text, but 1 + 2 is arithmetic, which is not converted.
                return left.IsText || right.IsText ? ([.. left.Parts, .. right.Parts], true) : null;

            case BooleanLiteral or NumericLiteral or UnaryExpression:
                return JsonLiteral.ToJson(expression) is { } constant ? ([new ConstantPart(constant)], false) : null;

            default:
                return null;
        }
    }
}
