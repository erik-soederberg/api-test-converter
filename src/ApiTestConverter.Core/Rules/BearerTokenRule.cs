using System.Text.RegularExpressions;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Rules;

/// <summary>Where the Bearer token comes from: a request whose test script saves it from the response.</summary>
/// <param name="Request">The request that returns the token, for example "Get token".</param>
/// <param name="Variable">The variable that Bearer auth uses, for example "token".</param>
/// <param name="JsonPath">Path to the token in the JSON response, for example "access_token" or "data.token".</param>
public sealed record TokenSource(TestRequest Request, string Variable, JsonPath JsonPath);

/// <summary>
/// Finds the request that fetches the Bearer token (difficulty D4), so the generated project
/// can fetch the token once in a fixture instead of depending on run order.
/// </summary>
/// <remarks>
/// Recognized forms, with any of collectionVariables, environment, globals or variables:
/// <code>
/// pm.collectionVariables.set("token", pm.response.json().access_token);
/// const json = pm.response.json(); pm.collectionVariables.set("token", json.access_token);
/// postman.setEnvironmentVariable("token", JSON.parse(responseBody).access_token);
/// </code>
/// </remarks>
public static partial class BearerTokenRule
{
    /// <summary>Returns the token source, or <see langword="null"/> if none is recognized.</summary>
    public static TokenSource? Find(TestSuite suite)
    {
        ArgumentNullException.ThrowIfNull(suite);

        var variable = BearerVariable(suite);
        if (variable is null)
        {
            return null;
        }

        foreach (var request in suite.Groups.SelectMany(g => g.Requests))
        {
            var saved = VariableRules.SavedFromResponse(request.Scripts.Test).FirstOrDefault(s => s.Name == variable);
            if (saved is not null)
            {
                return new TokenSource(request, variable, saved.Path);
            }
        }

        return null;
    }

    /// <summary>
    /// The variable used as Bearer token, when the token is exactly "{{name}}", or <see langword="null"/>.
    /// If requests use different variables, the most common one wins.
    /// </summary>
    public static string? BearerVariable(TestSuite suite) =>
        suite.Groups
            .SelectMany(g => g.Requests)
            .Where(r => r.Auth.Kind == TestAuthKind.Bearer)
            .Select(r => VariableReference().Match(r.Auth.Get("token") ?? ""))
            .Where(m => m.Success)
            .GroupBy(m => m.Groups["name"].Value, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

    [GeneratedRegex(@"^\s*\{\{(?<name>[^{}]+)\}\}\s*$")]
    private static partial Regex VariableReference();
}
