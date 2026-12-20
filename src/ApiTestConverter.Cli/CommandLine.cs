using System.Reflection;
using ApiTestConverter.Core.Ai;

namespace ApiTestConverter.Cli;

/// <summary>Picks the command from the first argument.</summary>
internal static class CommandLine
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int UsageError = 2;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0)
        {
            WriteUsage(error);
            return UsageError;
        }

        switch (args[0])
        {
            case "-h" or "--help" or "help":
                WriteUsage(output);
                return Success;

            case "--version":
                // With the commit, so a test result can be traced to the exact code.
                await output.WriteLineAsync(typeof(CommandLine).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion).ConfigureAwait(false);
                return Success;

            case "analyze":
                return await AnalyzeCommand.RunAsync(args[1..], output, error).ConfigureAwait(false);

            case "convert":
                return await ConvertCommand.RunAsync(args[1..], output, error).ConfigureAwait(false);

            default:
                await error.WriteLineAsync($"Unknown command \"{args[0]}\".").ConfigureAwait(false);
                WriteUsage(error);
                return UsageError;
        }
    }

    public static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("Usage:");
        writer.WriteLine("  apitest-converter analyze <collection.json>            Shows what the rules can convert. Writes no files");
        writer.WriteLine("  apitest-converter convert <collection.json> [options]  Converts the collection into an xUnit project");
        writer.WriteLine("  apitest-converter --version                            Shows the version");
        writer.WriteLine();
        writer.WriteLine("Options for convert:");
        writer.WriteLine("  -e, --environment <file>  Postman environment; repeat for more. The first is the default");
        writer.WriteLine("  -o, --output <folder>     Output folder (default: ./<CollectionName>.Tests)");
        writer.WriteLine("  --force                   Write into the output folder even if it is not empty");
        writer.WriteLine("  --ai <source>             Let Claude convert the scripts that the rules cannot, and build the project:");
        writer.WriteLine("                              claude-code  Claude Code on this computer, with your subscription");
        writer.WriteLine("                              api          Anthropic's API, paid per use");
        writer.WriteLine("  --run                     With --ai: also run the tests. They send real requests to the API");
        writer.WriteLine("  --model <id>              With --ai: the Claude model (default: " + ClaudeService.DefaultModel + ")");
        writer.WriteLine();
        writer.WriteLine("--ai sends scripts and generated tests to Anthropic. Credentials are masked, other test data is not.");
        writer.WriteLine("With --run, failure messages can contain parts of the API's responses, and they are sent too.");
        writer.WriteLine("For api, sign in with \"ant auth login\" or set ANTHROPIC_API_KEY.");
    }
}
