using ApiTestConverter.Core.Generation;

namespace ApiTestConverter.Tests.Generation;

public class CSharpCodeTests
{
    private const char LineSeparator = (char)0x2028;

    [Fact]
    public void Literal_escapes_quotes_backslashes_and_line_breaks()
    {
        Assert.Equal("\"a\\\"b\\\\c\\r\\n\"", CSharpCode.Literal("a\"b\\c\r\n"));
    }

    [Fact]
    public void Literal_escapes_unicode_line_separator()
    {
        Assert.Equal("\"a\\u2028b\"", CSharpCode.Literal($"a{LineSeparator}b"));
    }

    [Fact]
    public void Literal_keeps_swedish_letters()
    {
        Assert.Equal("\"åäö\"", CSharpCode.Literal("åäö"));
    }

    [Fact]
    public void Comment_lines_split_on_every_kind_of_line_break()
    {
        var lines = CSharpCode.CommentLines($"one\r\ntwo\nthree{LineSeparator}four");

        Assert.Equal(new[] { "one", "two", "three", "four" }, lines);
    }

    [Fact]
    public void Single_line_joins_lines_with_spaces()
    {
        Assert.Equal("Get token", CSharpCode.SingleLine("Get\ntoken"));
    }
}
