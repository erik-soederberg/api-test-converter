using System.Text.RegularExpressions;
using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Core.Reporting;

/// <summary>Builds the report for the requests of one group.</summary>
internal sealed partial class RequestReporter(TestSuite suite, TestGroup group, SecretMask secrets)
{
    /// <summary>The AI's own words can quote the script or a response, so they are only in the code.</summary>
    private const string NotByAi = ". The AI did not convert it either";

    /// <summary>Builds the report for one request.</summary>
    /// <param name="request">The request from the model.</param>
    /// <param name="checks">Checks that the rules converted.</param>
    /// <param name="unconverted">Checks that are left as TODO.</param>
    /// <param name="leftovers">What is left of the test scripts.</param>
    /// <param name="ai">What became of the AI task, if there was one.</param>
    /// <param name="common">The checks for every request. They are counted here too, because they run for this request.</param>
    public RequestReport Report(
        TestRequest request,
        IReadOnlyList<Check> checks,
        IReadOnlyList<UnconvertedCheck> unconverted,
        IReadOnlyList<string?> leftovers,
        AiOutcome? ai,
        CommonChecksBuilder common) => new(
            secrets.Apply(group.Name),
            secrets.Apply(request.Name),
            [.. common.Reports, .. Checks(checks, unconverted, ai, secrets)],
            OtherTodos(request, unconverted, [common.Remaining, .. leftovers], ai, Suffix(ai)),
            Warnings(request));

    /// <summary>The checks of one script: converted by the rules, by the AI, or left as TODO.</summary>
    public static IReadOnlyList<CheckReport> Checks(
        IReadOnlyList<Check> checks,
        IReadOnlyList<UnconvertedCheck> unconverted,
        AiOutcome? ai,
        SecretMask secrets) =>
        [
            .. checks.Select(check => new CheckReport(secrets.Apply(check.Name), ConvertedBy.Rules)),
            .. (ai?.Answer?.Checks ?? []).Select(check => new CheckReport(secrets.Apply(check.Name), ConvertedBy.Ai)),
            .. unconverted.Select(check => new CheckReport(
                check.Name is null ? "(name computed by the script)" : secrets.Apply(check.Name),
                ConvertedBy.Nothing,
                check.Reason + Suffix(ai))),
        ];

    private static string Suffix(AiOutcome? ai) => ai is { Replied: true } ? NotByAi : "";

    private List<TodoReport> OtherTodos(
        TestRequest request,
        IReadOnlyList<UnconvertedCheck> unconverted,
        IReadOnlyList<string?> leftovers,
        AiOutcome? ai,
        string suffix)
    {
        var todos = new List<TodoReport>();

        if (request.Auth.Kind is TestAuthKind.OAuth2 or TestAuthKind.Unsupported)
        {
            todos.Add(new TodoReport("Auth", $"The type \"{request.Auth.SourceType}\" is not supported"));
        }

        if (request.Body?.Kind == TestBodyKind.Unsupported)
        {
            todos.Add(new TodoReport("Request body", "The kind is not supported, for example a file upload"));
        }

        var preRequest = Reasons(new[] { suite.Scripts, group.Scripts, request.Scripts }
            .Select(scripts => PreRequestConverter.Convert(scripts.PreRequest).Remaining));
        if (preRequest is not null && string.IsNullOrWhiteSpace(ai?.Answer?.Setup))
        {
            todos.Add(new TodoReport("Pre-request script", preRequest + suffix));
        }

        var testScript = Reasons(leftovers);
        if (testScript is not null)
        {
            todos.Add(new TodoReport("Test script, outside the checks", testScript));
        }
        else if (!string.IsNullOrWhiteSpace(ai?.Answer?.Setup)
            && ai.Answer.NotConverted.Any(item => unconverted.All(check => check.Name != item.Source)))
        {
            todos.Add(new TodoReport("Part of the pre-request script", "The AI converted the rest. The TODO in the test says why"));
        }

        return todos;
    }

    private static string? Reasons(IEnumerable<string?> scripts)
    {
        var reasons = scripts.SelectMany(ScriptConverter.ReasonsOutsideChecks).Distinct(StringComparer.Ordinal).ToList();
        return reasons.Count == 0 ? null : string.Join(", ", reasons);
    }

    private static List<string> Warnings(TestRequest request)
    {
        var warnings = new List<string>();

        // Difficulty D7: the test is sent to this server, whichever environment is chosen.
        if (FixedServer().Match(request.Url) is { Success: true } url)
        {
            warnings.Add($"The URL is hard-coded to {url.Groups["scheme"].Value}{url.Groups["host"].Value}, so the chosen environment does not matter");
        }

        var credentials = request.Auth.Kind switch
        {
            TestAuthKind.Basic => request.Auth.Get("password"),
            TestAuthKind.Bearer => request.Auth.Get("token"),
            TestAuthKind.ApiKey => request.Auth.Get("value"),
            _ => null,
        };
        if (!string.IsNullOrEmpty(credentials) && !credentials.Contains("{{", StringComparison.Ordinal))
        {
            warnings.Add("The credential was written directly in Postman. It is not copied: set it as an environment variable");
        }

        return warnings;
    }

    /// <summary>A URL that starts with a server name and not with a variable. A user name and password are not captured.</summary>
    [GeneratedRegex(@"^(?<scheme>https?://)(?:[^/?#@]*@)?(?<host>[^/?#@{}]+)(?=[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex FixedServer();
}
