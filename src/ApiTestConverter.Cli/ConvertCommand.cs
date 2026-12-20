using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Reporting;
using ApiTestConverter.Core.Sources;
using ApiTestConverter.Core.Sources.Postman;

namespace ApiTestConverter.Cli;

/// <summary>apitest-converter convert: Postman collection -> xUnit project on disk.</summary>
internal static class ConvertCommand
{
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        var options = ConvertOptions.Parse(args, out var parseError);
        if (options is null)
        {
            await error.WriteLineAsync(parseError).ConfigureAwait(false);
            CommandLine.WriteUsage(error);
            return CommandLine.UsageError;
        }

        try
        {
            var suite = await new PostmanCollectionReader().ReadFileAsync(options.CollectionPath).ConfigureAwait(false);

            var environments = new List<TestEnvironment>();
            foreach (var path in options.EnvironmentPaths)
            {
                environments.Add(await new PostmanEnvironmentReader().ReadFileAsync(path).ConfigureAwait(false));
            }

            var project = new XunitProjectGenerator().Generate(suite, environments);
            var directory = Path.GetFullPath(options.OutputDirectory ?? project.Name);

            if (options.AiSource is not null)
            {
                await output.WriteLineAsync($"Asking {options.Model} about {project.AiTasks.Count} requests and building the project...").ConfigureAwait(false);
                IAiService service = options.AiSource == ConvertOptions.ClaudeCode ? new ClaudeCodeService(options.Model) : new ClaudeService(options.Model);
                var converter = new AiConverter(service, new DotnetRunner());
                var result = await converter.ConvertAsync(suite, environments, directory, options.Force, options.RunTests).ConfigureAwait(false);
                await WriteSummaryAsync(output, result.Project, directory).ConfigureAwait(false);
                return await WriteAiSummaryAsync(output, error, result).ConfigureAwait(false);
            }

            await GeneratedProjectWriter.WriteAsync(project, directory, options.Force).ConfigureAwait(false);
            await WriteSummaryAsync(output, project, directory).ConfigureAwait(false);
            return CommandLine.Success;
        }
        catch (CollectionFormatException ex)
        {
            await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return CommandLine.Failure;
        }
        catch (FileNotFoundException ex)
        {
            await error.WriteLineAsync($"File not found: {ex.FileName}").ConfigureAwait(false);
            return CommandLine.Failure;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var hint = options.Force ? "" : " Use --force to write into it anyway, or choose another folder with -o.";
            await error.WriteLineAsync(ex.Message + hint).ConfigureAwait(false);
            return CommandLine.Failure;
        }
    }

    /// <summary>Writes how the AI part went. The exit code is Failure if the AI could not be used or the project does not build.</summary>
    private static async Task<int> WriteAiSummaryAsync(TextWriter output, TextWriter error, AiResult result)
    {
        if (result.Models.Count > 0)
        {
            var usage = result.Usage;
            await output.WriteLineAsync(
                $"  AI: {result.TaskCount} requests, {string.Join(", ", result.Models)}, " +
                $"{usage.Input} input tokens ({usage.CachedInput} cached), {usage.Output} output tokens").ConfigureAwait(false);
            await output.WriteLineAsync("  " + result.TestRun switch
            {
                TestRunStatus.Done => "The tests were run. AI code that failed twice is left as TODO.",
                TestRunStatus.NotPossible => "The tests could not be run: every test failed. Check that the API is running and the environment variables are set.",
                _ => "The AI code builds but has not been run. Add --run, or run dotnet test.",
            }).ConfigureAwait(false);
        }

        if (result.ServiceError is not null)
        {
            await error.WriteLineAsync($"{result.ServiceError} What the AI did not answer is left as TODO.").ConfigureAwait(false);
        }

        if (!result.Builds)
        {
            await error.WriteLineAsync("The project does not build, also without the AI code. Run dotnet build in the folder to see why.").ConfigureAwait(false);
        }

        return result.ServiceError is null && result.Builds ? CommandLine.Success : CommandLine.Failure;
    }

    private static async Task WriteSummaryAsync(TextWriter output, GeneratedProject project, string directory)
    {
        var lines = new List<string>
        {
            $"Created {project.Name} in {directory}",
            $"  {project.ClassCount} test classes, {project.TestCount} tests, {project.TodoCount} TODO comments",
            $"  Postman checks: {project.CheckCount} converted by rules, " +
                (project.AiCheckCount > 0 ? $"{project.AiCheckCount} by AI, " : "") +
                $"{project.UnconvertedCheckCount} left as TODO",
        };

        if (project.Environments.Count > 0)
        {
            lines.Add(
                $"  Environments: {string.Join(", ", project.Environments)} " +
                $"(default {project.Environments[0]}, choose another with APITEST_ENVIRONMENT)");
        }

        if (project.TokenRequestName is not null)
        {
            lines.Add($"  Bearer token: fetched once with \"{project.TokenRequestName}\"");
        }

        if (project.SharedRequestNames.Count > 0)
        {
            var names = string.Join(", ", project.SharedRequestNames.Select(name => $"\"{name}\""));
            lines.Add($"  Sent once, because other tests need the response: {names}");
        }

        if (project.SecretEnvironmentVariables.Count > 0)
        {
            lines.Add($"  Set these environment variables before running: {string.Join(", ", project.SecretEnvironmentVariables)}");
        }

        lines.Add($"  Report: {Path.Combine(directory, ConversionReport.FileName)}");

        foreach (var line in lines)
        {
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }
    }
}

/// <summary>Arguments of the convert command.</summary>
internal sealed record ConvertOptions(
    string CollectionPath,
    IReadOnlyList<string> EnvironmentPaths,
    string? OutputDirectory,
    bool Force,
    string? AiSource,
    bool RunTests,
    string Model)
{
    public const string ClaudeCode = "claude-code";
    public const string Api = "api";

    /// <summary>Returns the options, or <see langword="null"/> and an error message if the arguments are wrong.</summary>
    public static ConvertOptions? Parse(string[] args, out string error)
    {
        string? collection = null;
        var environments = new List<string>();
        string? outputDirectory = null;
        var force = false;
        string? aiSource = null;
        var runTests = false;
        string? model = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-e" or "--environment":
                    if (!TryValue(args, ref i, arg, out var environment, out error))
                    {
                        return null;
                    }

                    environments.Add(environment);
                    break;

                case "-o" or "--output":
                    if (!TryValue(args, ref i, arg, out outputDirectory, out error))
                    {
                        return null;
                    }

                    break;

                case "--ai":
                    if (i + 1 >= args.Length || args[i + 1] is not (ClaudeCode or Api))
                    {
                        error = $"The option --ai needs a source: {ClaudeCode} or {Api}.";
                        return null;
                    }

                    aiSource = args[++i];
                    break;

                case "--run":
                    runTests = true;
                    break;

                case "--model":
                    if (!TryValue(args, ref i, arg, out model, out error))
                    {
                        return null;
                    }

                    break;

                case "--force":
                    force = true;
                    break;

                default:
                    if (arg.StartsWith('-'))
                    {
                        error = $"Unknown option \"{arg}\".";
                        return null;
                    }

                    if (collection is not null)
                    {
                        error = $"Only one collection can be converted at a time; \"{arg}\" is one too many.";
                        return null;
                    }

                    collection = arg;
                    break;
            }
        }

        if (collection is null)
        {
            error = "Give the path to a Postman collection.";
            return null;
        }

        if (aiSource is null && (runTests || model is not null))
        {
            error = "--run and --model can only be used with --ai.";
            return null;
        }

        error = "";
        return new ConvertOptions(collection, environments, outputDirectory, force, aiSource, runTests, model ?? ClaudeService.DefaultModel);
    }

    private static bool TryValue(
        string[] args,
        ref int i,
        string option,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value,
        out string error)
    {
        if (i + 1 >= args.Length || args[i + 1].StartsWith('-'))
        {
            value = null;
            error = $"The option {option} needs a value.";
            return false;
        }

        i++;
        value = args[i];
        error = "";
        return true;
    }
}
