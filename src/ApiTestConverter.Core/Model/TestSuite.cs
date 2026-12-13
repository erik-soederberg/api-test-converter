namespace ApiTestConverter.Core.Model;

/// <summary>
/// A test suite read from a source such as a Postman collection.
/// The model is neutral: it does not depend on Postman or on the test framework that is generated.
/// </summary>
/// <param name="Name">Name of the suite, for example the collection name.</param>
/// <param name="Groups">Groups of requests. A Postman folder becomes one group.</param>
/// <param name="Variables">Variables defined on the suite itself.</param>
/// <param name="Scripts">Scripts that run before and after every request in the suite.</param>
public sealed record TestSuite(
    string Name,
    IReadOnlyList<TestGroup> Groups,
    IReadOnlyList<TestVariable> Variables,
    TestScripts Scripts);

/// <summary>A group of requests that becomes one test class.</summary>
/// <param name="Name">Folder path, with nested folders joined by "/".</param>
/// <param name="Requests">Requests in the group, in source order.</param>
/// <param name="Scripts">Scripts from the folder and its parent folders, outermost first.</param>
public sealed record TestGroup(
    string Name,
    IReadOnlyList<TestRequest> Requests,
    TestScripts Scripts);

/// <summary>One HTTP request with its checks.</summary>
/// <param name="Name">Name of the request.</param>
/// <param name="Method">HTTP method in upper case.</param>
/// <param name="Url">URL as written in the source, with variables such as {{baseUrl}} kept.</param>
/// <param name="Headers">Enabled headers.</param>
/// <param name="Body">Request body, or <see langword="null"/> if there is none.</param>
/// <param name="Auth">Effective auth after inheritance from folders and the suite.</param>
/// <param name="Scripts">Scripts on the request itself.</param>
public sealed record TestRequest(
    string Name,
    string Method,
    string Url,
    IReadOnlyList<TestHeader> Headers,
    TestBody? Body,
    TestAuth Auth,
    TestScripts Scripts);

/// <summary>An HTTP header.</summary>
public sealed record TestHeader(string Name, string Value);

/// <summary>Kind of request body.</summary>
public enum TestBodyKind
{
    /// <summary>Raw text, such as JSON or XML.</summary>
    Raw,

    /// <summary>application/x-www-form-urlencoded fields.</summary>
    UrlEncoded,

    /// <summary>multipart/form-data fields.</summary>
    FormData,

    /// <summary>A GraphQL query.</summary>
    GraphQl,

    /// <summary>A body that the tool does not support, such as a file upload.</summary>
    Unsupported,
}

/// <summary>A request body.</summary>
/// <param name="Kind">Kind of body.</param>
/// <param name="Content">Raw text or GraphQL query; <see langword="null"/> for form bodies.</param>
/// <param name="Language">Language of raw text, for example "json", if the source says.</param>
/// <param name="Fields">Enabled form fields for form bodies; empty otherwise.</param>
public sealed record TestBody(
    TestBodyKind Kind,
    string? Content,
    string? Language,
    IReadOnlyList<TestHeader> Fields);

/// <summary>Kind of authentication.</summary>
public enum TestAuthKind
{
    /// <summary>No authentication.</summary>
    None,

    /// <summary>HTTP Basic.</summary>
    Basic,

    /// <summary>Bearer token.</summary>
    Bearer,

    /// <summary>API key in a header or the query string.</summary>
    ApiKey,

    /// <summary>OAuth 2.0.</summary>
    OAuth2,

    /// <summary>Another kind that the tool does not support. See <see cref="TestAuth.SourceType"/>.</summary>
    Unsupported,
}

/// <summary>Authentication for a request.</summary>
/// <param name="Kind">Kind of authentication.</param>
/// <param name="SourceType">Type name as written in the source, for example "digest".</param>
/// <param name="Parameters">Settings, for example "username" and "password" for Basic.</param>
public sealed record TestAuth(
    TestAuthKind Kind,
    string SourceType,
    IReadOnlyDictionary<string, string> Parameters)
{
    /// <summary>No authentication.</summary>
    public static TestAuth None { get; } = new(TestAuthKind.None, "noauth", new Dictionary<string, string>());

    /// <summary>Returns a parameter, or <see langword="null"/> if it is not set.</summary>
    public string? Get(string key) => Parameters.TryGetValue(key, out var value) ? value : null;
}

/// <summary>Scripts that run before and after a request.</summary>
/// <param name="PreRequest">Script that runs before the request, or <see langword="null"/>.</param>
/// <param name="Test">Script that runs after the response, or <see langword="null"/>.</param>
public sealed record TestScripts(string? PreRequest, string? Test)
{
    /// <summary>No scripts.</summary>
    public static TestScripts None { get; } = new(null, null);

    /// <summary>Whether there is any script.</summary>
    public bool IsEmpty => PreRequest is null && Test is null;
}

/// <summary>A variable.</summary>
/// <param name="Key">Name of the variable.</param>
/// <param name="Value">Value as text.</param>
/// <param name="IsSecret">Whether the value is a secret that must not be written to generated files.</param>
public sealed record TestVariable(string Key, string Value, bool IsSecret);

/// <summary>A set of variables for one environment, such as "Local" or "Test".</summary>
public sealed record TestEnvironment(string Name, IReadOnlyList<TestVariable> Variables);
