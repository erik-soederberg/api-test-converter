using System.Text.RegularExpressions;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Rules;

/// <summary>A variable that a request needs, and the earlier request that saves it.</summary>
/// <param name="Variable">The variable and where its value is in the response.</param>
/// <param name="Producer">The request that must be sent first.</param>
public sealed record VariableNeed(SavedVariable Variable, TestRequest Producer);

/// <summary>
/// Finds which requests depend on values saved by earlier requests (difficulty D4), for example
/// "Close created ticket" that uses the id saved by "Create ticket".
/// </summary>
/// <remarks>
/// The producer is the nearest earlier request that saves the variable: that is the value the request
/// would get when Postman runs the collection from the top. Only earlier requests count, so there are no cycles.
/// Requests are compared by reference, because two requests in a collection can have the same content.
/// </remarks>
public sealed partial class VariableFlow
{
    private readonly Dictionary<TestRequest, List<VariableNeed>> _needs = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TestRequest, HashSet<string>> _shared = new(ReferenceEqualityComparer.Instance);

    private VariableFlow()
    {
    }

    /// <summary>Requests whose response other requests need, in source order.</summary>
    public IReadOnlyList<TestRequest> Producers { get; private set; } = [];

    /// <summary>What <paramref name="request"/> needs before it can be sent and checked.</summary>
    public IReadOnlyList<VariableNeed> NeedsOf(TestRequest request) =>
        _needs.TryGetValue(request, out var needs) ? needs : [];

    /// <summary>Variables that <paramref name="request"/> saves and that other requests need.</summary>
    public IReadOnlySet<string> SharedBy(TestRequest request) =>
        _shared.TryGetValue(request, out var variables) ? variables : new HashSet<string>();

    /// <summary>Analyzes a suite.</summary>
    /// <param name="suite">The suite, with requests in the order Postman runs them.</param>
    /// <param name="tokenSource">The Bearer token, which the fixture handles; it is not part of the flow.</param>
    public static VariableFlow Analyze(TestSuite suite, TokenSource? tokenSource = null)
    {
        ArgumentNullException.ThrowIfNull(suite);

        var flow = new VariableFlow();
        var latest = new Dictionary<string, VariableNeed>(StringComparer.Ordinal);
        var order = new List<TestRequest>();

        foreach (var group in suite.Groups)
        {
            foreach (var request in group.Requests)
            {
                order.Add(request);

                foreach (var name in UsedBy(suite, group, request))
                {
                    if (name != tokenSource?.Variable && latest.TryGetValue(name, out var need))
                    {
                        flow.Add(request, need);
                    }
                }

                // A value that cannot be followed replaces the old one, so nobody gets an outdated value.
                foreach (var name in VariableRules.ChangedIn(request.Scripts.Test))
                {
                    latest.Remove(name);
                }

                foreach (var saved in VariableRules.SavedFromResponse(request.Scripts.Test))
                {
                    latest[saved.Name] = new VariableNeed(saved, request);
                }
            }
        }

        flow.Producers = order.Where(flow._shared.ContainsKey).ToList();
        return flow;
    }

    private void Add(TestRequest request, VariableNeed need)
    {
        if (!_needs.TryGetValue(request, out var needs))
        {
            _needs[request] = needs = [];
        }

        needs.Add(need);

        if (!_shared.TryGetValue(need.Producer, out var variables))
        {
            _shared[need.Producer] = variables = new HashSet<string>(StringComparer.Ordinal);
        }

        variables.Add(need.Variable.Name);
    }

    /// <summary>
    /// Variables in the URL, headers, body, auth and converted checks, except those that the
    /// request's own pre-request scripts set.
    /// </summary>
    private static IEnumerable<string> UsedBy(TestSuite suite, TestGroup group, TestRequest request)
    {
        var scripts = new[] { suite.Scripts, group.Scripts, request.Scripts };

        IEnumerable<string?> texts =
        [
            request.Url,
            request.Body?.Content,
            .. request.Headers.Concat(request.Body?.Fields ?? []).SelectMany(h => new[] { h.Name, h.Value }),
            .. request.Auth.Parameters.Values,
        ];

        var inRequest = texts.SelectMany(text => Reference().Matches(text ?? "")).Select(m => m.Groups["name"].Value);
        var inChecks = scripts
            .SelectMany(s => ScriptConverter.Convert(s.Test).Checks)
            .SelectMany(check => check.Assertions)
            .OfType<JsonEqualsVariable>()
            .Select(assertion => assertion.Variable);
        var setBefore = scripts
            .SelectMany(s => PreRequestConverter.Convert(s.PreRequest).Assignments)
            .Select(assignment => assignment.Variable);

        return inRequest.Concat(inChecks).Distinct(StringComparer.Ordinal).Except(setBefore, StringComparer.Ordinal).ToList();
    }

    [GeneratedRegex(@"\{\{(?<name>[^{}]+)\}\}")]
    private static partial Regex Reference();
}
