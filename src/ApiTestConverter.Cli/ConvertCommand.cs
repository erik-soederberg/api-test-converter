using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Sources;
using ApiTestConverter.Core.Sources.Postman;

namespace ApiTestConverter.Cli;

/// <summary>apitest-convert convert: Postman collection -> xUnit project on disk.</summary>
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

    private static async Task WriteSummaryAsync(TextWriter output, GeneratedProject project, string directory)
    {
        var lines = new List<string>
        {
            $"Created {project.Name} in {directory}",
            $"  {project.ClassCount} test classes, {project.TestCount} tests, {project.TodoCount} TODOs",
            $"  Postman checks: {project.CheckCount} converted by rules, {project.UnconvertedCheckCount} left as TODO",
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
    bool Force)
{
    /// <summary>Returns the options, or <see langword="null"/> and an error message if the arguments are wrong.</summary>
    public static ConvertOptions? Parse(string[] args, out string error)
    {
        string? collection = null;
        var environments = new List<string>();
        string? outputDirectory = null;
        var force = false;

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

        error = "";
        return new ConvertOptions(collection, environments, outputDirectory, force);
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
