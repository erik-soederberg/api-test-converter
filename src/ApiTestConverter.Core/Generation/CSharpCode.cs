using System.Globalization;
using System.Text;

namespace ApiTestConverter.Core.Generation;

/// <summary>Writes text from the source safely into C# code: as string literals or as comments.</summary>
public static class CSharpCode
{
    /// <summary>Characters that end a line in C#, and therefore also end a "//" comment.</summary>
    private static readonly char[] LineBreaks = ['\r', '\n', '\u0085', '\u2028', '\u2029'];

    /// <summary>A regular C# string literal with quotes, for example <c>"a\"b\n"</c>.</summary>
    public static string Literal(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var literal = new StringBuilder(value.Length + 2);
        literal.Append('"');

        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': literal.Append("\\\\"); break;
                case '"': literal.Append("\\\""); break;
                case '\n': literal.Append("\\n"); break;
                case '\r': literal.Append("\\r"); break;
                case '\t': literal.Append("\\t"); break;
                case '\0': literal.Append("\\0"); break;
                default:
                    // Control characters, Unicode line breaks and surrogates are written as \uXXXX
                    // so the literal stays on one line and the file stays valid UTF-8.
                    if (char.IsControl(c) || char.IsSurrogate(c) || Array.IndexOf(LineBreaks, c) >= 0)
                    {
                        literal.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        literal.Append(c);
                    }

                    break;
            }
        }

        literal.Append('"');
        return literal.ToString();
    }

    /// <summary>
    /// Splits text into lines that can each follow "//" safely. Every character that would end
    /// the comment early, including the Unicode line breaks U+0085, U+2028 and U+2029, starts a new line.
    /// </summary>
    public static IReadOnlyList<string> CommentLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return normalized.Split(LineBreaks).Select(line => line.TrimEnd()).ToList();
    }

    /// <summary>Text on a single comment line: line breaks become spaces.</summary>
    public static string SingleLine(string text) =>
        string.Join(" ", CommentLines(text).Where(line => line.Length > 0));
}
