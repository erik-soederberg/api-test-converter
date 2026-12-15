namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Source of the support classes in the generated project's Infrastructure folder.
/// </summary>
/// <remarks>
/// The classes are the same for every project, so they are kept as readable templates.
/// "__NAMESPACE__" is replaced with the project's namespace. The parts that depend on the
/// collection, such as fetching the token, are written by <see cref="XunitProjectGenerator"/>.
/// </remarks>
internal static class InfrastructureTemplates
{
    public const string NamespacePlaceholder = "__NAMESPACE__";
    public const string SecretsPlaceholder = "__SECRETS__";
    public const string InitializePlaceholder = "__INITIALIZE__";

    public const string ApiSettings =
        """
        using Microsoft.Extensions.Configuration;

        namespace __NAMESPACE__.Infrastructure;

        /// <summary>
        /// Variables for the selected environment. Later sources win:
        /// appsettings.json, appsettings.{environment}.json, environment variables named APITEST_{NAME}.
        /// The environment is chosen with APITEST_ENVIRONMENT, otherwise "Environment" in appsettings.json.
        /// </summary>
        __SECRETS__
        public sealed class ApiSettings
        {
            public const string EnvironmentVariablePrefix = "APITEST_";

            private ApiSettings(string? environment, IReadOnlyDictionary<string, string> variables)
            {
                Environment = environment;
                Variables = variables;
            }

            /// <summary>Name of the selected environment, or <see langword="null"/> if there is none.</summary>
            public string? Environment { get; }

            public IReadOnlyDictionary<string, string> Variables { get; }

            public static ApiSettings Load()
            {
                string basePath = AppContext.BaseDirectory;
                IConfigurationRoot defaults = new ConfigurationBuilder()
                    .SetBasePath(basePath)
                    .AddJsonFile("appsettings.json", optional: false)
                    .Build();

                string? environment = System.Environment.GetEnvironmentVariable(EnvironmentVariablePrefix + "ENVIRONMENT")
                    ?? defaults["Environment"];

                var builder = new ConfigurationBuilder()
                    .SetBasePath(basePath)
                    .AddJsonFile("appsettings.json", optional: false);

                if (!string.IsNullOrEmpty(environment))
                {
                    string file = $"appsettings.{environment}.json";
                    if (!File.Exists(Path.Combine(basePath, file)))
                    {
                        throw new InvalidOperationException($"There are no settings for the environment \"{environment}\": {file} is missing.");
                    }

                    builder.AddJsonFile(file, optional: false);
                }

                var variables = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (IConfigurationSection variable in builder.Build().GetSection("Variables").GetChildren())
                {
                    variables[variable.Key] =
                        System.Environment.GetEnvironmentVariable(EnvironmentVariableName(variable.Key)) ?? variable.Value ?? "";
                }

                return new ApiSettings(environment, variables);
            }

            /// <summary>For example "baseUrl" becomes "APITEST_BASEURL".</summary>
            public static string EnvironmentVariableName(string name)
            {
                var builder = new System.Text.StringBuilder(EnvironmentVariablePrefix);
                foreach (char c in name)
                {
                    builder.Append(char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');
                }

                return builder.ToString();
            }
        }

        """;

    public const string ApiVariables =
        """
        using System.Collections.Concurrent;

        namespace __NAMESPACE__.Infrastructure;

        /// <summary>
        /// Variables while the tests run: the values from the settings, plus values that are saved
        /// during the run, such as the Bearer token.
        /// </summary>
        public sealed class ApiVariables(IReadOnlyDictionary<string, string> initialValues)
        {
            private readonly ConcurrentDictionary<string, string> _values = new(initialValues, StringComparer.Ordinal);

            /// <summary>
            /// Value of a variable. A variable that is not in the settings can still be set with the
            /// environment variable APITEST_{NAME}. Returns <see langword="null"/> if it is not set anywhere.
            /// </summary>
            public string? Get(string name) =>
                _values.TryGetValue(name, out string? value)
                    ? value
                    : System.Environment.GetEnvironmentVariable(ApiSettings.EnvironmentVariableName(name));

            public void Set(string name, string value) => _values[name] = value;

            /// <summary>Replaces {{name}} with the value of the variable. Unknown variables are kept.</summary>
            public string Resolve(string text)
            {
                var result = new System.Text.StringBuilder();
                int position = 0;

                while (true)
                {
                    int start = text.IndexOf("{{", position, StringComparison.Ordinal);
                    int end = start < 0 ? -1 : text.IndexOf("}}", start + 2, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        break;
                    }

                    string? value = Get(text[(start + 2)..end]);
                    result.Append(text, position, start - position);
                    result.Append(value ?? text[start..(end + 2)]);
                    position = end + 2;
                }

                result.Append(text, position, text.Length - position);
                return result.ToString();
            }

            /// <summary>Names of the variables used in <paramref name="text"/>, for error messages.</summary>
            public static IEnumerable<string> NamesIn(string text)
            {
                int position = 0;
                while (true)
                {
                    int start = text.IndexOf("{{", position, StringComparison.Ordinal);
                    int end = start < 0 ? -1 : text.IndexOf("}}", start + 2, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        yield break;
                    }

                    yield return text[(start + 2)..end];
                    position = end + 2;
                }
            }
        }

        """;

    public const string ApiAuth =
        """
        namespace __NAMESPACE__.Infrastructure;

        /// <summary>Where an API key is sent.</summary>
        public enum ApiKeyLocation
        {
            Header,
            Query,
        }

        /// <summary>
        /// Authentication for one request. Values are templates such as "{{apiPassword}}",
        /// so no credentials are written in the tests; <see cref="AuthHandler"/> resolves them.
        /// </summary>
        public abstract record ApiAuth
        {
            /// <summary>Key under which the auth is stored in <see cref="HttpRequestMessage.Options"/>.</summary>
            public static readonly HttpRequestOptionsKey<ApiAuth> OptionsKey = new("ApiTestConverter.Auth");

            public static ApiAuth None { get; } = new NoAuth();

            public static ApiAuth Basic(string username, string password) => new BasicAuth(username, password);

            public static ApiAuth Bearer(string token) => new BearerAuth(token);

            public static ApiAuth ApiKey(string name, string value, ApiKeyLocation location) => new ApiKeyAuth(name, value, location);
        }

        public sealed record NoAuth : ApiAuth;

        public sealed record BasicAuth(string Username, string Password) : ApiAuth;

        public sealed record BearerAuth(string Token) : ApiAuth;

        public sealed record ApiKeyAuth(string Name, string Value, ApiKeyLocation Location) : ApiAuth;

        """;

    public const string AuthHandler =
        """
        using System.Net.Http.Headers;

        namespace __NAMESPACE__.Infrastructure;

        /// <summary>
        /// Adds authentication to each request, from the <see cref="ApiAuth"/> stored in the request's options.
        /// The values are resolved when the request is sent, so a token fetched in the fixture is used.
        /// </summary>
        public sealed class AuthHandler(ApiVariables variables) : DelegatingHandler(new HttpClientHandler())
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.Options.TryGetValue(ApiAuth.OptionsKey, out ApiAuth? auth))
                {
                    Apply(request, auth);
                }

                return base.SendAsync(request, cancellationToken);
            }

            private void Apply(HttpRequestMessage request, ApiAuth auth)
            {
                switch (auth)
                {
                    case BasicAuth basic:
                        string credentials = $"{Required(basic.Username, "username")}:{Required(basic.Password, "password")}";
                        request.Headers.Authorization = new AuthenticationHeaderValue(
                            "Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(credentials)));
                        break;

                    case BearerAuth bearer:
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Required(bearer.Token, "Bearer token"));
                        break;

                    case ApiKeyAuth apiKey when apiKey.Location == ApiKeyLocation.Header:
                        request.Headers.TryAddWithoutValidation(variables.Resolve(apiKey.Name), Required(apiKey.Value, "API key"));
                        break;

                    case ApiKeyAuth apiKey:
                        var uri = new UriBuilder(request.RequestUri!);
                        string query = uri.Query.TrimStart('?');
                        string parameter = $"{Uri.EscapeDataString(variables.Resolve(apiKey.Name))}={Uri.EscapeDataString(Required(apiKey.Value, "API key"))}";
                        uri.Query = query.Length == 0 ? parameter : $"{query}&{parameter}";
                        request.RequestUri = uri.Uri;
                        break;
                }
            }

            /// <summary>Resolves a credential and fails with a clear message if it has no value.</summary>
            private string Required(string template, string part)
            {
                string value = variables.Resolve(template);
                if (value.Length > 0 && !value.Contains("{{", StringComparison.Ordinal))
                {
                    return value;
                }

                string[] settings = ApiVariables.NamesIn(template)
                    .Select(name => $"{name} (environment variable {ApiSettings.EnvironmentVariableName(name)})")
                    .ToArray();
                string hint = settings.Length == 0 ? "" : $" Set {string.Join(", ", settings)}.";
                throw new InvalidOperationException($"The {part} \"{template}\" has no value.{hint}");
            }
        }

        """;

    public const string ApiClientFixture =
        """
        namespace __NAMESPACE__.Infrastructure;

        /// <summary>
        /// Shared by all test classes: settings, variables and one HttpClient with <see cref="AuthHandler"/>.
        /// Things that must happen once per test run, such as fetching the Bearer token, are done in
        /// <see cref="InitializeAsync"/>.
        /// </summary>
        public sealed class ApiClientFixture : IAsyncLifetime
        {
            public ApiClientFixture()
            {
                Settings = ApiSettings.Load();
                Variables = new ApiVariables(Settings.Variables);
                Client = new HttpClient(new AuthHandler(Variables));
            }

            public ApiSettings Settings { get; }

            public ApiVariables Variables { get; }

            public HttpClient Client { get; }

        __INITIALIZE__

            public Task DisposeAsync()
            {
                Client.Dispose();
                return Task.CompletedTask;
            }

            /// <summary>Sends a request with the given authentication.</summary>
            public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, ApiAuth auth)
            {
                request.Options.Set(ApiAuth.OptionsKey, auth);
                return Client.SendAsync(request);
            }

            /// <summary>Reads a value from a JSON response and saves it as a variable.</summary>
            private async Task SaveFromJsonAsync(HttpResponseMessage response, string variable, string jsonPath, string requestName)
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(
                        $"Could not get \"{variable}\": the request \"{requestName}\" returned {(int)response.StatusCode} {response.ReasonPhrase}.");
                }

                using System.Text.Json.JsonDocument json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                System.Text.Json.JsonElement value = json.RootElement;

                foreach (string property in jsonPath.Split('.'))
                {
                    if (value.ValueKind != System.Text.Json.JsonValueKind.Object || !value.TryGetProperty(property, out value))
                    {
                        throw new InvalidOperationException(
                            $"Could not get \"{variable}\": the response from \"{requestName}\" has no \"{jsonPath}\".");
                    }
                }

                Variables.Set(variable, value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString()! : value.GetRawText());
            }
        }

        """;

    public const string ApiCollection =
        """
        namespace __NAMESPACE__.Infrastructure;

        /// <summary>
        /// All test classes belong to this collection, so they share one <see cref="ApiClientFixture"/>
        /// and the token is fetched once. Classes in one collection run one after the other.
        /// </summary>
        [CollectionDefinition(Name)]
        public sealed class ApiCollection : ICollectionFixture<ApiClientFixture>
        {
            public const string Name = "Api";
        }

        """;

    public const string ApiTestBase =
        """
        namespace __NAMESPACE__.Infrastructure;

        /// <summary>Base class for the generated test classes.</summary>
        public abstract class ApiTestBase(ApiClientFixture fixture)
        {
            protected ApiClientFixture Fixture { get; } = fixture;

            /// <summary>Replaces {{name}} with the value of the variable.</summary>
            protected string Resolve(string text) => Fixture.Variables.Resolve(text);

            /// <summary>Sends a request with the given authentication.</summary>
            protected Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, ApiAuth auth) =>
                Fixture.SendAsync(request, auth);
        }

        """;
}
