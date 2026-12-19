using System.Text;
using ApiTestConverter.Core.Ai;

namespace ApiTestConverter.Core.Generation;

/// <summary>Builds source text line by line with indentation of four spaces, and counts TODOs.</summary>
/// <remarks>
/// Empty lines are tidied as they are written: never two in a row, never right after "{"
/// and never right before "}". The generator can then add spacing freely.
/// </remarks>
/// <param name="indent">Levels of indentation to start with.</param>
/// <param name="secrets">Removes secrets from scripts that are kept as comments.</param>
internal sealed class CodeWriter(int indent = 0, SecretMask? secrets = null)
{
    private readonly StringBuilder _text = new();
    private int _indent = indent;

    /// <summary>Number of TODO comments written.</summary>
    public int TodoCount { get; private set; }

    /// <summary>Writes one line at the current indentation. An empty line gets no indentation.</summary>
    public void Line(string line = "")
    {
        if (line.Length == 0)
        {
            if (_text.Length > 0 && !EndsWith("\n\n") && !EndsWith("{\n"))
            {
                _text.Append('\n');
            }

            return;
        }

        _text.Append(' ', _indent * 4).Append(line).Append('\n');
    }

    /// <summary>Writes "{" and indents the following lines.</summary>
    public void OpenBlock()
    {
        Line("{");
        _indent++;
    }

    /// <summary>Removes one level of indentation and writes "}" followed by <paramref name="suffix"/>.</summary>
    public void CloseBlock(string suffix = "")
    {
        if (EndsWith("\n\n"))
        {
            _text.Length--;
        }

        _indent--;
        Line("}" + suffix);
    }

    /// <summary>Indents the following lines one more level, for example the arguments of a long call.</summary>
    public void Indent() => _indent++;

    /// <summary>Removes one level of indentation.</summary>
    public void Unindent() => _indent--;

    /// <summary>Writes a TODO comment for something that was not converted.</summary>
    public void Todo(string text)
    {
        TodoCount++;
        Line($"// TODO: {CSharpCode.SingleLine(text)}");
    }

    /// <summary>
    /// Writes a TODO followed by the original script as comment lines, with an empty line before and after.
    /// Nothing is written if the script is empty.
    /// </summary>
    public void ScriptTodo(string heading, string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return;
        }

        Line();
        Todo(heading);
        foreach (var line in CSharpCode.CommentLines(secrets?.Apply(script.Trim()) ?? script.Trim()))
        {
            Line(line.Length == 0 ? "//" : $"//   {line}");
        }

        Line();
    }

    /// <summary>Number of the line that is written next, from 1.</summary>
    public int LineNumber => _text.ToString().Count(c => c == '\n') + 1;

    /// <summary>Writes C# with several lines at the current indentation.</summary>
    public void Code(string code)
    {
        foreach (var line in code.ReplaceLineEndings("\n").Trim('\n').Split('\n'))
        {
            Line(line.TrimEnd());
        }
    }

    /// <summary>Number of characters written, to use with <see cref="TextFrom"/>.</summary>
    public int Position => _text.Length;

    /// <summary>The text written since <paramref name="position"/>.</summary>
    public string TextFrom(int position) => _text.ToString(position, _text.Length - position);

    /// <summary>The text written so far.</summary>
    public override string ToString() => _text.ToString();

    private bool EndsWith(string value) =>
        _text.Length >= value.Length && _text.ToString(_text.Length - value.Length, value.Length) == value;
}
