using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Turns the auth of a request into an <c>ApiAuth</c> expression in the generated code, for example
/// <c>ApiAuth.Bearer("{{token}}")</c>. The generated AuthHandler resolves the variables at run time.
/// </summary>
/// <remarks>
/// A credential that was written directly in Postman, instead of as a {{variable}}, is never written
/// to the generated files. It is replaced with a new variable that has an empty placeholder, and a TODO
/// says which environment variable to set.
/// </remarks>
internal sealed class AuthCode(IEnumerable<string> existingVariables)
{
    private readonly HashSet<string> _takenNames = new(existingVariables, StringComparer.Ordinal);
    private readonly Dictionary<(string Kind, string Value), string> _variableByLiteral = [];
    private readonly List<string> _createdVariables = [];

    /// <summary>Variables created for credentials that were written directly in Postman.</summary>
    public IReadOnlyList<string> CreatedVariables => _createdVariables;

    /// <summary>The C# expression for <paramref name="auth"/>. TODOs are written to <paramref name="code"/>.</summary>
    public string Expression(TestAuth auth, CodeWriter code)
    {
        switch (auth.Kind)
        {
            case TestAuthKind.None:
                return "ApiAuth.None";

            case TestAuthKind.Basic:
                return $"ApiAuth.Basic({Plain(auth.Get("username"))}, " +
                       $"{Credential(auth.Get("password"), "authPassword", "Basic password", code)})";

            case TestAuthKind.Bearer:
                return $"ApiAuth.Bearer({Credential(auth.Get("token"), "authToken", "Bearer token", code)})";

            case TestAuthKind.ApiKey:
                var location = string.Equals(auth.Get("in"), "query", StringComparison.OrdinalIgnoreCase) ? "Query" : "Header";
                return $"ApiAuth.ApiKey({Plain(auth.Get("key"))}, " +
                       $"{Credential(auth.Get("value"), "authApiKey", "API key", code)}, ApiKeyLocation.{location})";

            case TestAuthKind.OAuth2:
                code.Todo("OAuth 2.0 is not supported. The request is sent without auth.");
                return "ApiAuth.None";

            default:
                code.Todo($"Auth of type \"{auth.SourceType}\" is not supported. The request is sent without auth.");
                return "ApiAuth.None";
        }
    }

    /// <summary>A value that is not secret, such as a user name or the name of the API key header.</summary>
    private static string Plain(string? value) => CSharpCode.Literal(value ?? "");

    /// <summary>A secret value: kept if it refers to variables, otherwise moved to a new variable.</summary>
    private string Credential(string? value, string baseName, string description, CodeWriter code)
    {
        value ??= "";
        if (value.Length == 0 || value.Contains("{{", StringComparison.Ordinal))
        {
            return CSharpCode.Literal(value);
        }

        // The same literal (for example a token on the collection) gets one variable, not one per request.
        if (!_variableByLiteral.TryGetValue((baseName, value), out var name))
        {
            name = CSharpNames.Unique(baseName, _takenNames);
            _variableByLiteral[(baseName, value)] = name;
            _createdVariables.Add(name);
        }

        code.Todo(
            $"The {description} was written directly in Postman. It is not copied here: " +
            $"set the variable \"{name}\" ({XunitProjectGenerator.EnvironmentVariableName(name)}).");

        return CSharpCode.Literal("{{" + name + "}}");
    }
}
