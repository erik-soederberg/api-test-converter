using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Acornima.Ast;

namespace ApiTestConverter.Core.Rules;

/// <summary>
/// Turns a JavaScript literal, such as <c>{ id: 1, tags: ["a"] }</c>, into JSON text.
/// Only constant values are accepted: a variable or a function call makes the literal unknown.
/// </summary>
internal static class JsonLiteral
{
    private static readonly JsonWriterOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Compact JSON for <paramref name="expression"/>, or <see langword="null"/> if it is not a constant.</summary>
    public static string? ToJson(Expression expression)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            if (!TryWrite(expression, writer))
            {
                return null;
            }
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>The text of a string literal, or <see langword="null"/>.</summary>
    public static string? String(Expression expression) => expression is StringLiteral literal ? literal.Value : null;

    /// <summary>The value of a whole-number literal, or <see langword="null"/>.</summary>
    public static int? Integer(Expression expression) =>
        Number(expression) is { } value && value == Math.Floor(value) && value is >= int.MinValue and <= int.MaxValue
            ? (int)value
            : null;

    /// <summary>The value of a number literal, also a negative one, or <see langword="null"/>.</summary>
    public static double? Number(Expression expression) => expression switch
    {
        NumericLiteral literal => literal.Value,
        UnaryExpression { Operator: Acornima.Operator.UnaryNegation, Argument: NumericLiteral literal } => -literal.Value,
        _ => null,
    };

    private static bool TryWrite(Expression expression, Utf8JsonWriter writer)
    {
        switch (expression)
        {
            case StringLiteral literal:
                writer.WriteStringValue(literal.Value);
                return true;

            case BooleanLiteral literal:
                writer.WriteBooleanValue(literal.Value);
                return true;

            case NullLiteral:
                writer.WriteNullValue();
                return true;

            case ArrayExpression array:
                writer.WriteStartArray();
                foreach (var element in array.Elements)
                {
                    // A hole ([1, , 2]) or a spread ([...items]) is not a constant.
                    if (element is not Expression item || !TryWrite(item, writer))
                    {
                        return false;
                    }
                }

                writer.WriteEndArray();
                return true;

            case ObjectExpression obj:
                writer.WriteStartObject();
                foreach (var node in obj.Properties)
                {
                    if (node is not Property { Computed: false, Method: false, Value: Expression value } property
                        || PropertyName(property.Key) is not { } name)
                    {
                        return false;
                    }

                    writer.WritePropertyName(name);
                    if (!TryWrite(value, writer))
                    {
                        return false;
                    }
                }

                writer.WriteEndObject();
                return true;

            default:
                if (Number(expression) is { } number && double.IsFinite(number))
                {
                    // Whole numbers are written without decimals, as JavaScript prints them.
                    writer.WriteRawValue(number == Math.Floor(number) && Math.Abs(number) < 1e15
                        ? ((long)number).ToString(CultureInfo.InvariantCulture)
                        : number.ToString("R", CultureInfo.InvariantCulture));
                    return true;
                }

                return false;
        }
    }

    private static string? PropertyName(Expression key) => key switch
    {
        Identifier identifier => identifier.Name,
        StringLiteral literal => literal.Value,
        NumericLiteral literal => literal.Value.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };
}
