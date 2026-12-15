using System.Text;

namespace ApiTestConverter.Core.Generation;

/// <summary>Builds source text line by line with indentation of four spaces.</summary>
/// <remarks>
/// Empty lines are tidied as they are written: never two in a row, never right after "{"
/// and never right before "}". The generator can then add spacing freely.
/// </remarks>
internal sealed class CodeWriter
{
    private readonly StringBuilder _text = new();
    private int _indent;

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

    public override string ToString() => _text.ToString();

    private bool EndsWith(string value) =>
        _text.Length >= value.Length && _text.ToString(_text.Length - value.Length, value.Length) == value;
}
