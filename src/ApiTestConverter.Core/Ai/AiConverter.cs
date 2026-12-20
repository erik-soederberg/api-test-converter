using System.Text.Json;
using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Ai;

/// <summary>
/// Converts what the rules could not: asks the AI, inserts the answers, builds the project and, if wanted,
/// runs the tests. Answers that do not work are tried once more and then left as TODO.
/// </summary>
/// <remarks>
/// The whole project is built at once, not once per answer. Errors are connected to an answer by the line
/// in the file (build) or by the name of the check (run). The project always ends in a state that builds,
/// because the last resort is the project without the AI.
/// </remarks>
public sealed class AiConverter(IAiService service, IProjectRunner runner)
{
    private readonly XunitProjectGenerator _generator = new();

    /// <summary>Converts a suite and writes the project to <paramref name="directory"/>.</summary>
    /// <param name="suite">The suite to convert.</param>
    /// <param name="environments">Environments, as for <see cref="XunitProjectGenerator.Generate"/>.</param>
    /// <param name="directory">Output folder.</param>
    /// <param name="overwrite">Whether the folder may already have files.</param>
    /// <param name="runTests">
    /// Whether to run the tests too. They send real requests to the API, and failure messages with parts of
    /// the responses are sent to the AI in the second attempt.
    /// </param>
    /// <param name="cancellationToken">Stops the conversion.</param>
    public async Task<AiResult> ConvertAsync(
        TestSuite suite,
        IReadOnlyList<TestEnvironment> environments,
        string directory,
        bool overwrite = false,
        bool runTests = false,
        CancellationToken cancellationToken = default)
    {
        var secrets = SecretMask.For(suite, environments);
        var project = _generator.Generate(suite, environments);

        // Written first: an output folder that is not empty must stop the conversion before the AI costs anything.
        await GeneratedProjectWriter.WriteAsync(project, directory, overwrite, cancellationToken).ConfigureAwait(false);

        var attempts = project.AiTasks.Select(task => new AiAttempt(task)).ToList();
        var inserted = new List<AiAttempt>();
        var usage = AiUsage.None;
        var models = new SortedSet<string>(StringComparer.Ordinal);
        var run = runTests ? TestRunStatus.NotPossible : TestRunStatus.NotRequested;
        string? serviceError = null;

        await AskAsync(attempts, attempt => AiPrompt.For(attempt.Task, secrets)).ConfigureAwait(false);

        // Each round either uses up the second attempt of an answer or takes an answer out, so this ends.
        // Normally there are one or two rounds.
        BuildResult build;
        while (true)
        {
            build = await WriteAndBuildAsync().ConfigureAwait(false);

            if (!build.Success)
            {
                if (inserted.Count == 0)
                {
                    break;
                }

                Blame(build);
            }
            else if (runTests && inserted.Any(a => !a.HasRun))
            {
                // The first run is of all tests, to see that the API answers. After that only new answers are run,
                // to not send more requests than needed. An answer that is a part of every test needs them all.
                var tests = run == TestRunStatus.Done && inserted.All(a => a.HasRun || !a.Task.RunsInEveryTest) ? inserted.Where(a => !a.HasRun).Select(a => a.Task.Id).ToList() : null;
                await RunAsync(tests).ConfigureAwait(false);
            }

            var retries = attempts.Where(a => a.Problems.Count > 0 && a.CanRetry).ToList();
            if (retries.Count > 0 && serviceError is null)
            {
                await AskAsync(retries, attempt => AiPrompt.Retry(attempt.Task, secrets, attempt.Text!, attempt.Problems)).ConfigureAwait(false);
            }
            else if (build.Success)
            {
                break;
            }
        }

        if (inserted.Any(a => !a.IsUsable))
        {
            // Checks that failed when they were run become TODO. The rest of those answers has been built already.
            attempts.ForEach(attempt => attempt.KeepOnlyWhatWorks());
            build = await WriteAndBuildAsync().ConfigureAwait(false);
        }

        return new AiResult(project, attempts.Count, usage, models.ToList(), build.Success, run, serviceError);

        async Task AskAsync(IReadOnlyList<AiAttempt> toAsk, Func<AiAttempt, AiPrompt> prompt)
        {
            foreach (var attempt in toAsk)
            {
                if (serviceError is not null)
                {
                    attempt.Fail("The AI service could not be used.");
                    continue;
                }

                try
                {
                    var reply = await service.AskAsync(prompt(attempt), cancellationToken).ConfigureAwait(false);
                    usage = usage.Add(reply.Usage);
                    models.Add(reply.Model);
                    attempt.Receive(reply.Text);
                }
                catch (AiServiceException ex)
                {
                    serviceError = ex.Message;
                    attempt.Fail("The AI service could not be used.");
                }
            }
        }

        async Task<BuildResult> WriteAndBuildAsync()
        {
            inserted = attempts.Where(a => a.IsUsable).ToList();
            project = _generator.Generate(suite, environments, attempts.ToDictionary(a => a.Task.Id, a => a.Outcome, StringComparer.Ordinal));
            await GeneratedProjectWriter.WriteAsync(project, directory, overwrite: true, cancellationToken).ConfigureAwait(false);
            return await runner.BuildAsync(directory, cancellationToken).ConfigureAwait(false);
        }

        void Blame(BuildResult failed)
        {
            // The line numbers are those of the project that was built.
            var places = project.AiTasks.ToDictionary(t => t.Id, StringComparer.Ordinal);
            var found = false;

            foreach (var error in failed.Errors)
            {
                // A missing brace gives errors further down, so the nearest answer above the error is blamed.
                var culprit = inserted
                    .Where(a => FirstLine(places[a.Task.Id], error.File) <= error.Line)
                    .MaxBy(a => FirstLine(places[a.Task.Id], error.File));

                if (culprit is not null)
                {
                    culprit.AddProblem($"Build error: {error.Message}{SourceLine(project, error)}");
                    found = true;
                }
            }

            if (!found)
            {
                inserted.ForEach(a => a.AddProblem("The project did not build with this code."));
            }
        }

        async Task RunAsync(IReadOnlyList<string>? tests)
        {
            var outcomes = await runner.TestAsync(directory, tests, cancellationToken).ConfigureAwait(false);

            // If everything fails, the API is not running or a secret is missing. That says nothing about the answers.
            // The exception is a check that is a part of every test, when it is the only one that failed in a test.
            if (tests is null && !outcomes.Any(o => o.Passed || inserted.Any(a => a.IsOnlyFailureIn(o))))
            {
                return;
            }

            run = TestRunStatus.Done;
            foreach (var attempt in inserted)
            {
                if (attempt.Task.RunsInEveryTest)
                {
                    attempt.Ran(outcomes.FirstOrDefault(attempt.HasFailureIn) ?? new TestOutcome(attempt.Task.Id, true, ""), secrets);
                }
                else if (outcomes.FirstOrDefault(o => o.Name.EndsWith("." + attempt.Task.Id, StringComparison.Ordinal)) is { } outcome)
                {
                    attempt.Ran(outcome, secrets);
                }
            }
        }
    }

    /// <summary>
    /// Where the answer to a task starts in a file, or <see langword="null"/> if it is not in that file.
    /// The answer to a shared request is in two files: the setup in the fixture and the checks in the test class.
    /// </summary>
    private static int? FirstLine(AiTask task, string file) =>
        file == $"{task.ClassName}.cs" ? task.FirstLine
        : file == SharedRequestCode.FileName && task.PreRequestScript is not null ? task.Shared?.FirstLine
        : null;

    /// <summary>The line with the error, so the AI can see which part of its answer it is.</summary>
    private static string SourceLine(GeneratedProject project, BuildError error)
    {
        var lines = project.Files.FirstOrDefault(f => f.Path.Split('/')[^1] == error.File)?.Content.Split('\n');
        return lines is not null && error.Line >= 1 && error.Line <= lines.Length
            ? $" In the line: {lines[error.Line - 1].Trim()}"
            : "";
    }
}

/// <summary>Whether the tests were run.</summary>
public enum TestRunStatus
{
    /// <summary>The user did not ask for it.</summary>
    NotRequested,

    /// <summary>Every test failed, so the API or a setting is missing, or the project did not build.</summary>
    NotPossible,

    /// <summary>The tests were run.</summary>
    Done,
}

/// <summary>Result of a conversion with AI.</summary>
/// <param name="Project">The project as it was written to disk.</param>
/// <param name="TaskCount">Number of requests that the AI was asked about.</param>
/// <param name="Usage">Tokens for all calls.</param>
/// <param name="Models">The models that answered.</param>
/// <param name="Builds">Whether the project builds.</param>
/// <param name="TestRun">Whether the tests were run.</param>
/// <param name="ServiceError">Why the AI could not be used, or <see langword="null"/>.</param>
public sealed record AiResult(
    GeneratedProject Project,
    int TaskCount,
    AiUsage Usage,
    IReadOnlyList<string> Models,
    bool Builds,
    TestRunStatus TestRun,
    string? ServiceError);
