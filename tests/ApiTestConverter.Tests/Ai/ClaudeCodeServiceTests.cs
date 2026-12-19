using ApiTestConverter.Core.Ai;

namespace ApiTestConverter.Tests.Ai;

/// <summary>Reading the output of Claude Code. The program itself is not run here.</summary>
public class ClaudeCodeServiceTests
{
    [Fact]
    public void Answer_model_and_tokens_are_read()
    {
        var reply = ClaudeCodeService.ParseReply(
            """
            {
              "type": "result", "subtype": "success", "is_error": false, "stop_reason": "tool_use",
              "usage": { "input_tokens": 2, "cache_creation_input_tokens": 100, "cache_read_input_tokens": 1000, "output_tokens": 59 },
              "modelUsage": { "claude-haiku-5-5": { "outputTokens": 17 }, "claude-opus-5-5": { "outputTokens": 59 } },
              "result": "{\"setup\":\"\"}",
              "structured_output": { "setup": "" }
            }
            """,
            "");

        Assert.Equal("{ \"setup\": \"\" }", reply.Text);
        Assert.Equal("claude-opus-5-5", reply.Model);
        Assert.Equal(new AiUsage(1102, 1000, 59), reply.Usage);
    }

    [Theory]
    [InlineData("{ \"subtype\": \"success\", \"is_error\": true, \"result\": \"Please run /login\" }", "", "Please run /login")]
    [InlineData("", "error: unknown option '--safe-mode'", "unknown option")]
    public void Claude_code_that_cannot_be_used_is_a_service_error(string output, string error, string expected)
    {
        var exception = Assert.Throws<AiServiceException>(() => ClaudeCodeService.ParseReply(output, error));

        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public void Answer_without_the_right_format_is_not_a_service_error()
    {
        var reply = ClaudeCodeService.ParseReply("{ \"subtype\": \"error_max_structured_output_retries\", \"is_error\": true }", "");

        Assert.Equal("", reply.Text);
    }

    [Fact]
    public void Refusal_has_no_text()
    {
        Assert.Null(ClaudeCodeService.ParseReply("{ \"subtype\": \"success\", \"is_error\": true, \"stop_reason\": \"refusal\", \"result\": \"No\" }", "").Text);
    }
}
