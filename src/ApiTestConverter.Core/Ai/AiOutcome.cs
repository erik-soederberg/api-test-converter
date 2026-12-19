namespace ApiTestConverter.Core.Ai;

/// <summary>What became of an <see cref="AiTask"/>: an answer to insert, or the reason why there is none.</summary>
public sealed record AiOutcome(AiAnswer? Answer, string? Failure)
{
    public static AiOutcome Of(AiAnswer answer) => new(answer, null);

    public static AiOutcome Failed(string reason) => new(null, reason);
}
