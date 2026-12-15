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
        writer.WriteLine("  apitest-convert convert <collection.json> [options]");
        writer.WriteLine();
        writer.WriteLine("Converts a Postman collection into an xUnit project.");
        writer.WriteLine();
        writer.WriteLine("Options:");
        writer.WriteLine("  -e, --environment <file>  Postman environment; repeat for more. The first is the default");
        writer.WriteLine("  -o, --output <folder>     Output folder (default: ./<CollectionName>.Tests)");
        writer.WriteLine("  --force                   Write into the output folder even if it is not empty");
    }
}
