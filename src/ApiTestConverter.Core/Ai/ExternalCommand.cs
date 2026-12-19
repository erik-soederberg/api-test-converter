using System.Diagnostics;
using System.Text;

namespace ApiTestConverter.Core.Ai;

/// <summary>Runs another program and reads what it writes.</summary>
internal static class ExternalCommand
{
    /// <summary>Runs <paramref name="file"/> until it is done.</summary>
    /// <param name="file">Program to run, without a shell, so arguments need no escaping.</param>
    /// <param name="arguments">Arguments.</param>
    /// <param name="directory">Working directory.</param>
    /// <param name="input">Text for the program's standard input, or <see langword="null"/>.</param>
    /// <param name="environment">Changes the environment variables that the program gets.</param>
    /// <param name="cancellationToken">Stops the program.</param>
    /// <exception cref="System.ComponentModel.Win32Exception">The program is not found.</exception>
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string file,
        IEnumerable<string> arguments,
        string directory,
        string? input,
        Action<IDictionary<string, string?>> environment,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        environment(start.Environment);

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{file} could not be started.");
        try
        {
            // Read while writing: a program that fills its output would otherwise wait forever.
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);

            try
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The program ended without reading its input. Its exit code and output say why.
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    /// <summary>Removes the API credentials.</summary>
    public static void RemoveAnthropicVariables(IDictionary<string, string?> environment)
    {
        foreach (var name in environment.Keys.Where(k => k.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            environment.Remove(name);
        }
    }
}
