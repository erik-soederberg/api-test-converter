namespace ApiTestConverter.Core.Ai;

/// <summary>An AI that answers a prompt. Claude in real use, a fake in the tests.</summary>
public interface IAiService
{
    /// <summary>Sends one prompt.</summary>
    /// <exception cref="AiServiceException">The service could not be used at all, for example without credentials.</exception>
    Task<AiReply> AskAsync(AiPrompt prompt, CancellationToken cancellationToken = default);
}

/// <summary>A reply from the AI.</summary>
/// <param name="Text">JSON that follows <see cref="AiAnswer.JsonSchema"/>, or <see langword="null"/> if the AI declined.</param>
/// <param name="Model">The model that answered.</param>
/// <param name="Usage">Tokens used.</param>
public sealed record AiReply(string? Text, string Model, AiUsage Usage);

/// <summary>Number of tokens, for the cost and the evaluation.</summary>
/// <param name="Input">All input tokens, cached or not.</param>
/// <param name="CachedInput">The part of <paramref name="Input"/> that was read from the cache, at a lower price.</param>
/// <param name="Output">Output tokens, including what the model thinks before it answers.</param>
public sealed record AiUsage(long Input, long CachedInput, long Output)
{
    public static AiUsage None { get; } = new(0, 0, 0);

    public AiUsage Add(AiUsage other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Input + other.Input, CachedInput + other.CachedInput, Output + other.Output);
    }
}

/// <summary>The AI service cannot be used. The message is written for the user.</summary>
public sealed class AiServiceException(string message, Exception? innerException = null) : Exception(message, innerException);
