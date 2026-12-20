using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Sources;
using ApiTestConverter.Core.Sources.Postman;

namespace ApiTestConverter.Cli;

/// <summary>
/// apitest-converter analyze: shows what the rules can convert. Writes no files, sends no requests and uses no AI.
/// </summary>
internal static class AnalyzeCommand
{
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length != 1 || args[0].StartsWith('-'))
        {
            await error.WriteLineAsync("analyze needs the path to one Postman collection, and has no options.").ConfigureAwait(false);
            CommandLine.WriteUsage(error);
            return CommandLine.UsageError;
        }

        try
        {
            var suite = await new PostmanCollectionReader().ReadFileAsync(args[0]).ConfigureAwait(false);

            // The same generator as convert, so the numbers are the same. The project stays in memory.
            var project = new XunitProjectGenerator().Generate(suite);
            await output.WriteAsync(project.Report.ToMarkdown()).ConfigureAwait(false);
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
            await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return CommandLine.Failure;
        }
    }
}
