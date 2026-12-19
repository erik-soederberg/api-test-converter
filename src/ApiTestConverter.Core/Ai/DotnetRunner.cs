using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ApiTestConverter.Core.Ai;

/// <summary>Builds and runs a generated project with the dotnet command.</summary>
public sealed partial class DotnetRunner : IProjectRunner
{
    public async Task<BuildResult> BuildAsync(string directory, CancellationToken cancellationToken = default)
    {
        var (exitCode, output) = await DotnetAsync(
            directory, ["build", "--nologo", "-p:UseSharedCompilation=false"], cancellationToken).ConfigureAwait(false);
        return new BuildResult(exitCode == 0, ParseErrors(output));
    }

    public async Task<IReadOnlyList<TestOutcome>> TestAsync(
        string directory,
        IReadOnlyList<string>? tests,
        CancellationToken cancellationToken = default)
    {
        var results = Directory.CreateTempSubdirectory("apitest-results-");
        try
        {
            List<string> arguments =
                ["test", "--no-build", "--nologo", "--logger", "trx;LogFileName=results.trx", "--results-directory", results.FullName];
            if (tests is not null)
            {
                arguments.AddRange(["--filter", string.Join("|", tests.Select(test => $"FullyQualifiedName~.{test}"))]);
            }

            await DotnetAsync(directory, arguments, cancellationToken).ConfigureAwait(false);

            var file = Path.Combine(results.FullName, "results.trx");
            return File.Exists(file) ? ParseResults(XDocument.Load(file)) : [];
        }
        finally
        {
            results.Delete(recursive: true);
        }
    }

    /// <summary>Compiler errors in the output of dotnet build. MSBuild prints each one twice.</summary>
    internal static IReadOnlyList<BuildError> ParseErrors(string output) =>
        CompilerError().Matches(output)
            .Select(m => new BuildError(
                m.Groups["file"].Value.Split('/', '\\')[^1].Trim(),
                int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture),
                m.Groups["message"].Value.Trim()))
            .Distinct()
            .ToList();

    /// <summary>Test results in a TRX file.</summary>
    internal static IReadOnlyList<TestOutcome> ParseResults(XDocument trx) =>
        trx.Descendants()
            .Where(element => element.Name.LocalName == "UnitTestResult")
            .Select(result => new TestOutcome(
                (string?)result.Attribute("testName") ?? "",
                (string?)result.Attribute("outcome") == "Passed",
                result.Descendants().FirstOrDefault(element => element.Name.LocalName == "Message")?.Value ?? ""))
            .ToList();

    private static async Task<(int ExitCode, string Output)> DotnetAsync(
        string directory,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        var (exitCode, output, error) = await ExternalCommand.RunAsync(
            "dotnet",
            arguments,
            directory,
            input: null,
            environment =>
            {
                // English messages, and no background processes that keep the output open after the command is done.
                environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
                environment["MSBUILDDISABLENODEREUSE"] = "1";
                environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

                // The generated code does not need the credentials for the AI.
                ExternalCommand.RemoveAnthropicVariables(environment);
            },
            cancellationToken).ConfigureAwait(false);

        return (exitCode, output + error);
    }

    /// <summary>C:\project\A.cs(12,5): error CS0103: The name ... [C:\project\A.csproj]</summary>
    [GeneratedRegex(
        @"^\s*(?<file>[^\r\n]+?\.cs)\((?<line>\d+),\d+\): error (?<message>CS\d+: [^\r\n]*?)(?: \[[^\]\r\n]+\])?\r?$",
        RegexOptions.Multiline)]
    private static partial Regex CompilerError();
}
