using System.Text.RegularExpressions;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Ai;

/// <summary>Removes secrets from text before it is sent to the AI (difficulty D15).</summary>
/// <remarks>
/// Two steps: values that are known to be secret, and text that looks like a credential. The second step
/// cannot find everything, for example a password in an ordinary sentence. It rather masks too much: then the
/// AI leaves the check as TODO. Test data that is not a credential, such as names in a body, is not masked.
/// </remarks>
public sealed partial class SecretMask
{
    /// <summary>Replaces a secret that has no variable.</summary>
    public const string Placeholder = "<secret>";

    /// <summary>Shorter values are too common in ordinary text to be replaced everywhere.</summary>
    private const int MinimumKnownLength = 4;

    private readonly List<(string Value, string Replacement)> _known = [];

    private SecretMask()
    {
    }

    /// <summary>
    /// A mask that knows the secret variables and the credentials that are written directly in the auth settings.
    /// A known variable is replaced with <c>{{name}}</c>, so the AI can use it.
    /// </summary>
    public static SecretMask For(TestSuite suite, IReadOnlyList<TestEnvironment> environments)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(environments);

        var mask = new SecretMask();

        foreach (var variable in suite.Variables.Concat(environments.SelectMany(e => e.Variables)).Where(v => v.IsSecret))
        {
            mask.Add(variable.Value, "{{" + variable.Key + "}}");
        }

        foreach (var auth in suite.Groups.SelectMany(g => g.Requests).Select(r => r.Auth))
        {
            foreach (var name in new[] { "password", "token", "value" })
            {
                if (auth.Get(name) is { } value && !value.Contains("{{", StringComparison.Ordinal))
                {
                    mask.Add(value, Placeholder);
                }
            }
        }

        // Longest first, if one secret is a part of another.
        mask._known.Sort((a, b) => b.Value.Length.CompareTo(a.Value.Length));
        return mask;
    }

    /// <summary>The text without secrets.</summary>
    public string Apply(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        foreach (var (value, replacement) in _known)
        {
            text = text.Replace(value, replacement, StringComparison.Ordinal);
        }

        text = JsonWebToken().Replace(text, Placeholder);
        text = UrlPassword().Replace(text, "${before}" + Placeholder + "@");
        text = AuthorizationValue().Replace(text, "${scheme} " + Placeholder);

        return NamedSecret().Replace(text, match =>
        {
            var value = match.Groups["value"].Value;
            var keep = string.IsNullOrWhiteSpace(value)
                || value.Contains("{{", StringComparison.Ordinal)
                || value.Contains(Placeholder, StringComparison.Ordinal)
                || value.Trim() is "Bearer" or "Basic";
            return keep ? match.Value : match.Groups["before"].Value + Placeholder + match.Groups["quote"].Value;
        });
    }

    private void Add(string value, string replacement)
    {
        if (value.Length >= MinimumKnownLength && _known.All(k => k.Value != value))
        {
            _known.Add((value, replacement));
        }
    }

    [GeneratedRegex(@"\beyJ[\w-]+\.[\w-]+\.[\w-]*")]
    private static partial Regex JsonWebToken();

    /// <summary>https://user:password@host</summary>
    [GeneratedRegex(@"(?<before>://[^\s/:@""']+:)[^\s/@""']+@")]
    private static partial Regex UrlPassword();

    /// <summary>"Bearer abc123". A digit or sign is required, so "Basic information" is not masked.</summary>
    [GeneratedRegex(@"\b(?<scheme>Bearer|Basic) (?=[A-Za-z0-9._~+/=-]*[0-9._~+/=-])[A-Za-z0-9._~+/=-]{6,}")]
    private static partial Regex AuthorizationValue();

    /// <summary>
    /// A text that belongs to a name that ends with password, token, api key and so on:
    /// <c>password: "x"</c>, <c>"X-Api-Key": "x"</c>, <c>set("token", "x")</c>, <c>\"password\": \"x\"</c>.
    /// </summary>
    [GeneratedRegex(
        @"(?<before>(?:password|passwd|pwd|secret|token|api[-_ ]?key|authorization)(?:\\?[""'`])?\)?\s*(?:[:,]|={1,3})\s*(?:[\w.]+\()?(?<quote>\\?[""'`]))(?<value>(?:\\.|(?!\k<quote>).)*?)\k<quote>",
        RegexOptions.IgnoreCase)]
    private static partial Regex NamedSecret();
}
