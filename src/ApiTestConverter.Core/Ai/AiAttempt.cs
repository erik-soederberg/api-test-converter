using System.Text.Json;

namespace ApiTestConverter.Core.Ai;

/// <summary>The state of one <see cref="AiTask"/> while <see cref="AiConverter"/> works: the answer and what is wrong with it.</summary>
internal sealed class AiAttempt(AiTask task)
{
    private const int MaxReasonLength = 300;

    private readonly Dictionary<string, string> _failedChecks = new(StringComparer.Ordinal);
    private string? _failure;
    private int _replies;

    public AiTask Task { get; } = task;

    /// <summary>The latest reply as text.</summary>
    public string? Text { get; private set; }

    public AiAnswer? Answer { get; private set; }

    public List<string> Problems { get; } = [];

    /// <summary>Whether the test with this answer has been run.</summary>
    public bool HasRun { get; private set; }

    /// <summary>An answer without known problems, which is inserted in the project.</summary>
    public bool IsUsable => Answer is not null && Problems.Count == 0;

    /// <summary>There is a reply to improve, and it is the first one. A request that the AI declined is not sent again.</summary>
    public bool CanRetry => Text is not null && _replies == 1;

    public AiOutcome Outcome => IsUsable
        ? AiOutcome.Of(Answer!)
        : AiOutcome.Failed(Shorten(_failure ?? Problems.FirstOrDefault() ?? "There is no answer."), replied: _replies > 0);

    public void Receive(string? text)
    {
        _replies++;
        Text = text;
        Answer = null;
        HasRun = false;
        Problems.Clear();
        _failedChecks.Clear();

        if (text is null)
        {
            Fail("The AI declined to answer.");
            return;
        }

        try
        {
            Answer = AiAnswer.Parse(text);
            Problems.AddRange(Answer.ProblemsFor(Task));
        }
        catch (JsonException)
        {
            Problems.Add("The answer does not follow the JSON format.");
        }
    }

    public void Fail(string reason)
    {
        Answer = null;
        Text = null;
        _failure = reason;
    }

    public void AddProblem(string problem)
    {
        if (!Problems.Contains(problem))
        {
            Problems.Add(problem);
        }
    }

    /// <summary>Whether a check from this answer, which is a part of every test, failed in the test.</summary>
    public bool HasFailureIn(TestOutcome outcome) => FailedIn(outcome, (message, name) => message.Contains(name, StringComparison.Ordinal));

    /// <summary>Whether such a check was the only one that failed. The message then starts with its name.</summary>
    public bool IsOnlyFailureIn(TestOutcome outcome) => FailedIn(outcome, (message, name) => message.TrimStart().StartsWith(name, StringComparison.Ordinal));

    private bool FailedIn(TestOutcome outcome, Func<string, string, bool> matches) =>
        Task.RunsInEveryTest && !outcome.Passed && Answer is not null && Answer.Checks.Any(check => matches(outcome.Message, check.Name + ": "));

    /// <summary>Connects a failed test to the checks from the AI, by the name that each message starts with.</summary>
    public void Ran(TestOutcome outcome, SecretMask secrets)
    {
        HasRun = true;
        if (outcome.Passed || Answer is null)
        {
            return;
        }

        var lines = outcome.Message.Split('\n').Select(line => line.TrimStart('-', ' ').TrimEnd('\r')).ToList();

        foreach (var check in Answer.Checks)
        {
            var start = check.Name + ": ";
            if (lines.FirstOrDefault(line => line.StartsWith(start, StringComparison.Ordinal)) is { } line)
            {
                var reason = Shorten(secrets.Apply(line[start.Length..]));
                _failedChecks[check.Name] = reason;
                AddProblem($"The check \"{check.Name}\" failed when it was run: {reason}");
            }
        }

        // No check from the AI failed, but its setup code runs before everything else in the test.
        if (_failedChecks.Count == 0 && !string.IsNullOrWhiteSpace(Answer.Setup))
        {
            AddProblem($"The test failed when it was run: {Shorten(secrets.Apply(outcome.Message.ReplaceLineEndings(" ")))}");
        }
    }

    /// <summary>After the last run: checks that failed become TODO, and the others are kept.</summary>
    public void KeepOnlyWhatWorks()
    {
        if (Answer is null || _failedChecks.Count == 0)
        {
            return;
        }

        Answer = Answer with
        {
            Checks = Answer.Checks.Where(check => !_failedChecks.ContainsKey(check.Name)).ToList(),
            NotConverted =
            [
                .. Answer.NotConverted,
                .. _failedChecks.Select(failed => new AiNotConverted(failed.Key, $"The converted check failed when it was run: {failed.Value}")),
            ],
        };
        _failedChecks.Clear();
        Problems.Clear();
    }

    private static string Shorten(string text) => text.Length <= MaxReasonLength ? text : text[..MaxReasonLength] + "...";
}
