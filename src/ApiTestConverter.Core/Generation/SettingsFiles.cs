using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Writes appsettings.json and one appsettings.{environment}.json per environment.
/// Secrets get an empty value: the real value is set as an environment variable when the tests run.
/// </summary>
internal static class SettingsFiles
{
    private static readonly JsonWriterOptions Options = new()
    {
        Indented = true,
        NewLine = "\n",

        // The files are read by people and by configuration, not by a browser,
        // so letters such as å and characters such as & are written as they are.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>A variable in a settings file, with its value already blanked if it is secret.</summary>
    public sealed record Entry(string Key, string Value);

    /// <summary>appsettings.json: the default environment and the variables shared by all environments.</summary>
    public static string Base(string? defaultEnvironment, IEnumerable<Entry> variables) =>
        Write(defaultEnvironment, variables);

    /// <summary>appsettings.{environment}.json: the variables of one environment.</summary>
    public static string Environment(IEnumerable<Entry> variables) =>
        Write(environment: null, variables);

    private static string Write(string? environment, IEnumerable<Entry> variables)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartObject();

            if (environment is not null)
            {
                writer.WriteString("Environment", environment);
            }

            writer.WriteStartObject("Variables");
            foreach (var variable in variables)
            {
                writer.WriteString(variable.Key, variable.Value);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }
}
