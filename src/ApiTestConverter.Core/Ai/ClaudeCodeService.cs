using System.ComponentModel;
using System.Text.Json;

namespace ApiTestConverter.Core.Ai;

/// <summary>Asks Claude through Claude Code on this computer, with the user's own subscription.</summary>
/// <remarks>
/// Needs no API key: the user is already signed in to Claude Code. The questions count towards the limits of
/// the subscription. Claude Code is started without tools, settings, CLAUDE.md and MCP servers, so it only
/// answers the prompt and the result does not depend on how the user has set it up.
/// </remarks>
public sealed class ClaudeCodeService(string model = ClaudeService.DefaultModel) : IAiService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    public async Task<AiReply> AskAsync(AiPrompt prompt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        string[] arguments =
        [
            "--print",
            "--output-format", "json",
            "--model", model,
            "--effort", "high",
            "--system-prompt", prompt.System,
            "--json-schema", AiAnswer.JsonSchema,
            "--tools", "",
            "--safe-mode",
            "--strict-mcp-config",
            "--no-session-persistence",
        ];

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            // The scripts are sent as input, not as an argument: the length of a command line is limited.
            var (_, output, error) = await ExternalCommand.RunAsync(
                FindClaude(), arguments, Path.GetTempPath(), prompt.User, PrepareEnvironment, timeout.Token).ConfigureAwait(false);
            return ParseReply(output, error);
        }
        catch (Win32Exception ex)
        {
            throw new AiServiceException("Claude Code was not found. Install it and sign in, or use --ai api.", ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiServiceException("Claude Code did not answer in time.", ex);
        }
    }

    /// <summary>Reads the JSON that "claude --print --output-format json" writes.</summary>
    internal static AiReply ParseReply(string output, string error)
    {
        JsonElement reply;
        try
        {
            using var document = JsonDocument.Parse(output);
            reply = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            var message = string.IsNullOrWhiteSpace(error) ? output : error;
            throw new AiServiceException($"Claude Code could not be used: {message.Trim()}", ex);
        }

        var usage = reply.TryGetProperty("usage", out var tokens)
            ? new AiUsage(
                Number(tokens, "input_tokens") + Number(tokens, "cache_read_input_tokens") + Number(tokens, "cache_creation_input_tokens"),
                Number(tokens, "cache_read_input_tokens"),
                Number(tokens, "output_tokens"))
            : AiUsage.None;

        if (Text(reply, "stop_reason") == "refusal")
        {
            return new AiReply(null, Model(reply), usage);
        }

        if (reply.TryGetProperty("structured_output", out var answer) && answer.ValueKind == JsonValueKind.Object)
        {
            return new AiReply(answer.GetRawText(), Model(reply), usage);
        }

        // For example not signed in, limit reached or unknown model. The text explains it.
        if (reply.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True
            && Text(reply, "subtype")?.StartsWith("error_", StringComparison.Ordinal) != true)
        {
            throw new AiServiceException($"Claude Code could not be used: {Text(reply, "result")}");
        }

        // Claude answered, but not in the right format. That is a problem with this answer only.
        return new AiReply(Text(reply, "result") ?? "", Model(reply), usage);
    }

    /// <summary>The model that wrote the answer. Claude Code also uses a small model for things around it.</summary>
    private static string Model(JsonElement reply) =>
        reply.TryGetProperty("modelUsage", out var models) && models.ValueKind == JsonValueKind.Object
            ? models.EnumerateObject().OrderByDescending(m => Number(m.Value, "outputTokens")).Select(m => m.Name).FirstOrDefault() ?? "unknown"
            : "unknown";

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Number(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : 0;

    private static void PrepareEnvironment(IDictionary<string, string?> environment)
    {
        // With an API key Claude Code would use, and charge, the API instead of the subscription.
        ExternalCommand.RemoveAnthropicVariables(environment);

        // Set when the converter itself is started from Claude Code.
        environment.Remove("CLAUDECODE");
    }

    /// <summary>
    /// The program itself. On Windows, npm installs "claude.cmd" in the PATH, which cannot be started
    /// without a shell, so the program that it points to is used.
    /// </summary>
    private static string FindClaude()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "claude";
        }

        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] candidates =
            [
                Path.Combine(folder, "claude.exe"),
                Path.Combine(folder, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"),
            ];

            if (candidates.FirstOrDefault(File.Exists) is { } found)
            {
                return found;
            }
        }

        return "claude";
    }
}
