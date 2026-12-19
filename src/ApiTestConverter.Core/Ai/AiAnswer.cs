using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ApiTestConverter.Core.Ai;

/// <summary>The AI's answer for one <see cref="AiTask"/>: pieces of C#, never a whole test file.</summary>
/// <remarks>
/// The tool inserts the pieces into the generated test, so the AI cannot change or remove
/// what the rules have converted.
/// </remarks>
/// <param name="Setup">Statements before the request is built, or an empty string.</param>
/// <param name="Checks">The converted Postman checks.</param>
/// <param name="Helpers">Static local functions that the checks use, or an empty string.</param>
/// <param name="NotConverted">What the AI could not convert. It stays as TODO.</param>
public sealed partial record AiAnswer(
    string Setup,
    IReadOnlyList<AiCheck> Checks,
    string Helpers,
    IReadOnlyList<AiNotConverted> NotConverted)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>
    /// JSON schema of the answer, for the API's structured outputs. Every property is required and no
    /// other properties are allowed, which structured outputs demand.
    /// </summary>
    public const string JsonSchema =
        """
        {
          "type": "object",
          "properties": {
            "setup": { "type": "string" },
            "checks": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "body": { "type": "string" }
                },
                "required": ["name", "body"],
                "additionalProperties": false
              }
            },
            "helpers": { "type": "string" },
            "notConverted": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "source": { "type": "string" },
                  "reason": { "type": "string" }
                },
                "required": ["source", "reason"],
                "additionalProperties": false
              }
            }
          },
          "required": ["setup", "checks", "helpers", "notConverted"],
          "additionalProperties": false
        }
        """;

    /// <summary>Reads an answer.</summary>
    /// <exception cref="JsonException">The text does not follow <see cref="JsonSchema"/>.</exception>
    public static AiAnswer Parse(string json) =>
        JsonSerializer.Deserialize<AiAnswer>(json, Options) ?? throw new JsonException("The answer is null.");

    /// <summary>
    /// What is wrong with the answer as a whole, as messages that can be sent back to the AI.
    /// Finds checks that were forgotten, invented or answered twice, which a build would not notice.
    /// </summary>
    public IReadOnlyList<string> ProblemsFor(AiTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        var problems = new List<string>();
        var expected = task.CheckNames.GroupBy(name => name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var converted = Checks.Select(check => check.Name).ToList();

        foreach (var (name, count) in expected)
        {
            var answered = converted.Count(n => n == name) + NotConverted.Count(n => n.Source == name);
            if (answered < count)
            {
                problems.Add($"The check \"{name}\" is missing, both in checks and in notConverted.");
            }
            else if (answered > count)
            {
                problems.Add($"The check \"{name}\" is answered {answered} times but occurs {count} time(s) in the script.");
            }
        }

        problems.AddRange(converted
            .Where(name => !expected.ContainsKey(name))
            .Distinct(StringComparer.Ordinal)
            .Select(name => $"The check \"{name}\" does not exist in the script. Use the exact name, or put it in notConverted if the name is computed."));
        problems.AddRange(Checks
            .Where(check => string.IsNullOrWhiteSpace(check.Body))
            .Select(check => $"The check \"{check.Name}\" has no code."));

        if (task.PreRequestScript is not null && string.IsNullOrWhiteSpace(Setup) && NotConverted.Count == 0)
        {
            problems.Add("The pre-request script is missing, both in setup and in notConverted.");
        }

        if (task.PreRequestScript is null && !string.IsNullOrWhiteSpace(Setup))
        {
            problems.Add("There is no pre-request script to convert, so setup must be empty.");
        }

        // The code is built and run on the user's machine, and a script could try to steer the AI.
        // This stops the obvious cases; it does not replace the review.
        foreach (var match in new[] { Setup, Helpers }.Concat(Checks.Select(c => c.Body)).SelectMany(code => NotAllowed().Matches(code)).DistinctBy(m => m.Value))
        {
            problems.Add($"The code may not use \"{match.Value}\".");
        }

        return problems;
    }

    [GeneratedRegex(@"\b(?:Process|ProcessStartInfo|File|FileInfo|Directory|Environment|Assembly|Activator|Registry)\b(?=\s*[.(])|\bSystem\.(?:IO|Reflection|Runtime)\b|\bDllImport\b|\bunsafe\b|^\s*#\w+", RegexOptions.Multiline)]
    private static partial Regex NotAllowed();
}

/// <summary>A converted Postman check.</summary>
/// <param name="Name">Name of the <c>pm.test</c>.</param>
/// <param name="Body">C# statements.</param>
public sealed record AiCheck(string Name, string Body);

/// <summary>Something that the AI could not convert.</summary>
/// <param name="Source">Name of the <c>pm.test</c>, or the statement.</param>
/// <param name="Reason">What is missing, for the TODO comment.</param>
public sealed record AiNotConverted(string Source, string Reason);
