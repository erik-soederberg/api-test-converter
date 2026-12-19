using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace ApiTestConverter.Core.Ai;

/// <summary>Asks Claude through Anthropic's API.</summary>
/// <remarks>
/// Credentials come from the environment variable ANTHROPIC_API_KEY or from "ant auth login"; the SDK finds them.
/// The SDK also retries when the service is busy.
/// </remarks>
public sealed class ClaudeService(string model = ClaudeService.DefaultModel) : IAiService
{
    public const string DefaultModel = "claude-opus-5-5";

    /// <summary>Room for the answer and for what the model thinks before it.</summary>
    private const int MaxTokens = 16000;

    private static readonly Dictionary<string, JsonElement> Schema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(AiAnswer.JsonSchema)!;

    private readonly AnthropicClient _client = new();

    public async Task<AiReply> AskAsync(AiPrompt prompt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        var parameters = new MessageCreateParams
        {
            Model = model,
            MaxTokens = MaxTokens,

            // The rule files are the same in every request, so they are read from the cache after the first one.
            System = new List<BetaTextBlockParam>
            {
                new() { Text = prompt.System, CacheControl = new BetaCacheControlEphemeral() },
            },
            Messages = [new BetaUserMessageParam { Content = prompt.User }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.High,
                Format = new BetaJsonOutputFormat { Schema = Schema },
            },

            // If the model's safety filter stops a request, another model answers it in the same call.
            Fallbacks = new Default(),
            Betas = ["server-side-fallback-2026-07-01"],
        };

        try
        {
            var message = await _client.Beta.Messages.Create(parameters, cancellationToken).ConfigureAwait(false);
            var text = string.Concat(message.Content.Select(block => block.Value).OfType<BetaTextBlock>().Select(block => block.Text));
            var cached = message.Usage.CacheReadInputTokens ?? 0;
            var usage = new AiUsage(
                message.Usage.InputTokens + cached + (message.Usage.CacheCreationInputTokens ?? 0),
                cached,
                message.Usage.OutputTokens);

            return new AiReply(message.StopReason == "refusal" ? null : text, message.Model.Raw(), usage);
        }
        catch (AnthropicUnauthorizedException ex)
        {
            throw new AiServiceException("Claude did not accept the credentials. Run \"ant auth login\" or set ANTHROPIC_API_KEY.", ex);
        }
        catch (AnthropicNotFoundException ex)
        {
            throw new AiServiceException($"The model \"{model}\" was not found.", ex);
        }
        catch (AnthropicRateLimitException ex)
        {
            throw new AiServiceException("Claude's rate limit is reached. Wait a moment and try again.", ex);
        }
        catch (AnthropicException ex)
        {
            // For example no credit, no network or no credentials at all.
            throw new AiServiceException($"Claude could not be used: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiServiceException("Claude did not answer in time.", ex);
        }
    }
}
