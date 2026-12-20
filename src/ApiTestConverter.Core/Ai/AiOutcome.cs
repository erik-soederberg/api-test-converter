namespace ApiTestConverter.Core.Ai;

/// <summary>What became of an <see cref="AiTask"/>: an answer to insert, or the reason why there is none.</summary>
/// <param name="Answer">The answer, or <see langword="null"/>.</param>
/// <param name="Failure">Why there is no answer, or <see langword="null"/>.</param>
/// <param name="Replied">Whether the AI replied at all. It did not if the service could not be used.</param>
public sealed record AiOutcome(AiAnswer? Answer, string? Failure, bool Replied = true)
{
    public static AiOutcome Of(AiAnswer answer) => new(answer, null);

    public static AiOutcome Failed(string reason, bool replied = true) => new(null, reason, replied);
}
