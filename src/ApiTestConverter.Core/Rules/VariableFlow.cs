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
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);
    private bool _readsUnknown;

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

    /// <summary>
    /// Whether anything in the suite may read <paramref name="variable"/>: a <c>{{name}}</c> in a request, a variable
    /// value or a script, or a script that reads it. If not, saving it changes no test.
    /// </summary>
    public bool IsRead(string variable) => _readsUnknown || _read.Contains(variable);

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
        flow.FindReads(suite);
        return flow;
    }

    private void FindReads(TestSuite suite)
    {
        var scripts = new List<TestScripts> { suite.Scripts };
        var texts = suite.Variables.Select(v => v.Value).ToList();

        foreach (var group in suite.Groups)
        {
            scripts.Add(group.Scripts);
            foreach (var request in group.Requests)
            {
                scripts.Add(request.Scripts);
                texts.AddRange(
                [
                    request.Url,
                    request.Body?.Content ?? "",
                    .. request.Headers.Concat(request.Body?.Fields ?? []).SelectMany(h => new[] { h.Name, h.Value }),
                    .. request.Auth.Parameters.Values,
                ]);
            }
        }

        foreach (var script in scripts.SelectMany(s => new[] { s.PreRequest, s.Test }).OfType<string>())
        {
            texts.Add(script);
            _read.UnionWith(VariableRules.ReadIn(script, out var unknown));
            _readsUnknown |= unknown;
        }

        _read.UnionWith(texts.SelectMany(text => Reference().Matches(text ?? "")).Select(m => m.Groups["name"].Value));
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
    /// Variables in the URL, headers, body and auth, and variables that the scripts of the request read, except those
    /// that the request's own pre-request scripts set.
    /// </summary>
    /// <remarks>
    /// A read in a script counts even if the rules do not convert the script: the AI converts it later, and its code
    /// reads the same variable. Reading it in a converted check, as in <c>to.eql(pm.variables.get("id"))</c>, counts too.
    /// </remarks>
    private static IEnumerable<string> UsedBy(TestSuite suite, TestGroup group, TestRequest request)
    {
        var scripts = new[] { suite.Scripts, group.Scripts, request.Scripts }
            .SelectMany(s => new[] { s.PreRequest, s.Test })
            .OfType<string>()
            .ToList();

        IEnumerable<string?> texts =
        [
            request.Url,
            request.Body?.Content,
            .. request.Headers.Concat(request.Body?.Fields ?? []).SelectMany(h => new[] { h.Name, h.Value }),
            .. request.Auth.Parameters.Values,
            .. scripts,
        ];

        var referenced = texts.SelectMany(text => Reference().Matches(text ?? "")).Select(m => m.Groups["name"].Value);
        var readByScripts = scripts.SelectMany(script => VariableRules.ReadIn(script, out _));
        var setBefore = new[] { suite.Scripts, group.Scripts, request.Scripts }
            .SelectMany(s => PreRequestConverter.Convert(s.PreRequest).Assignments)
            .Select(assignment => assignment.Variable);

        return referenced.Concat(readByScripts).Distinct(StringComparer.Ordinal).Except(setBefore, StringComparer.Ordinal).ToList();
    }

    [GeneratedRegex(@"\{\{(?<name>[^{}]+)\}\}")]
    private static partial Regex Reference();
}
