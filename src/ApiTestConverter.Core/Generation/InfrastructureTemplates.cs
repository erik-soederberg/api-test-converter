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

            /// <summary>A copy that does not change when variables are set later.</summary>
            public ApiVariables Copy() => new(_values);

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
        public sealed partial class ApiClientFixture : IAsyncLifetime
        {
            public ApiClientFixture()
            {
                Settings = ApiSettings.Load();
                Variables = new ApiVariables(Settings.Variables);
                Client = new HttpClient(new AuthHandler(Variables));

                // HttpClient sends no Accept header by itself, and some APIs refuse such requests.
                // A request with its own Accept header keeps it.
                Client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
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

            /// <summary>
            /// Sends a request with the given authentication and reads the whole response.
            /// The time includes reading the body, as Postman's response time does.
            /// </summary>
            public async Task<ApiResponse> SendAsync(HttpRequestMessage request, ApiAuth auth)
            {
                request.Options.Set(ApiAuth.OptionsKey, auth);
                ApiVariables variables = Variables.Copy();

                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                HttpResponseMessage message = await Client.SendAsync(request);
                string text = await message.Content.ReadAsStringAsync();
                stopwatch.Stop();

                return new ApiResponse(message, text, stopwatch.Elapsed, variables);
            }

            /// <summary>Reads a value from a JSON response and saves it as a variable.</summary>
            /// <param name="response">The response with the value.</param>
            /// <param name="variable">The variable to set.</param>
            /// <param name="requestName">Name of the request, for error messages.</param>
            /// <param name="path">Property names (string) and array indexes (int) of the value.</param>
            public void SaveFromJson(ApiResponse response, string variable, string requestName, params object[] path)
            {
                if (!response.Message.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(
                        $"Could not get \"{variable}\": the request \"{requestName}\" returned {response.StatusCode} {response.Message.ReasonPhrase}.");
                }

                try
                {
                    Variables.Set(variable, JsonAssert.TextAt(response.Json, path));
                }
                catch (Xunit.Sdk.XunitException ex)
                {
                    throw new InvalidOperationException($"Could not get \"{variable}\" from \"{requestName}\": {ex.Message}", ex);
                }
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

    public const string SourceOrderer =
        """
        using Xunit.Abstractions;
        using Xunit.Sdk;

        [assembly: TestCaseOrderer("__NAMESPACE__.Infrastructure.SourceOrderer", "__NAMESPACE__")]

        namespace __NAMESPACE__.Infrastructure;

        /// <summary>
        /// Runs the tests of a class in the order they are written, which is the order of the Postman folder.
        /// Tests that share data depend on it: a ticket must be closed before it is deleted.
        /// </summary>
        public sealed class SourceOrderer : ITestCaseOrderer
        {
            /// <remarks>The compiler numbers the methods (MetadataToken) in the order they are written.</remarks>
            public IEnumerable<TTestCase> OrderTestCases<TTestCase>(IEnumerable<TTestCase> testCases)
                where TTestCase : ITestCase =>
                testCases.OrderBy(testCase => testCase.TestMethod.Method.ToRuntimeMethod().MetadataToken);
        }

        """;

    public const string ApiTestBase =
        """
        namespace __NAMESPACE__.Infrastructure;

        /// <summary>Base class for the generated test classes.</summary>
        public abstract partial class ApiTestBase(ApiClientFixture fixture)
        {
            protected ApiClientFixture Fixture { get; } = fixture;

            /// <summary>Replaces {{name}} with the value of the variable.</summary>
            protected string Resolve(string text) => Fixture.Variables.Resolve(text);

            /// <summary>Sends a request with the given authentication and reads the whole response.</summary>
            protected Task<ApiResponse> SendAsync(HttpRequestMessage request, ApiAuth auth) =>
                Fixture.SendAsync(request, auth);

            /// <summary>
            /// One Postman check (pm.test) for <c>Assert.Multiple</c>. If it fails, the message starts
            /// with the name of the check, so it is clear which Postman test failed.
            /// </summary>
            protected static Action Check(string name, Action assertion) => () =>
            {
                try
                {
                    assertion();
                }
                catch (Exception ex)
                {
                    throw new Xunit.Sdk.XunitException($"{name}: {ex.Message}");
                }
            };
        }

        """;

    public const string ApiResponse =
        """
        using System.Text.Json;

        namespace __NAMESPACE__.Infrastructure;

        /// <summary>A response that has been read in full, with the time it took.</summary>
        public sealed class ApiResponse(HttpResponseMessage message, string text, TimeSpan elapsed, ApiVariables variables) : IDisposable
        {
            private JsonElement? _json;

            public HttpResponseMessage Message { get; } = message;

            public int StatusCode => (int)Message.StatusCode;

            /// <summary>The body as text.</summary>
            public string Text { get; } = text;

            /// <summary>Time from sending the request until the whole body was read.</summary>
            public TimeSpan Elapsed { get; } = elapsed;

            /// <summary>The variables as they were when the request was sent.</summary>
            public ApiVariables Variables { get; } = variables;

            /// <summary>The body as JSON. Fails with a clear message if the body is not JSON.</summary>
            public JsonElement Json => _json ??= ParseJson();

            /// <summary>The value of a header, or <see langword="null"/> if the response does not have it.</summary>
            public string? Header(string name) =>
                Message.Headers.TryGetValues(name, out IEnumerable<string>? values)
                || Message.Content.Headers.TryGetValues(name, out values)
                    ? string.Join(", ", values)
                    : null;

            public void Dispose() => Message.Dispose();

            private JsonElement ParseJson()
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(Text);
                    return document.RootElement.Clone();
                }
                catch (JsonException ex)
                {
                    string start = Text.Length > 100 ? Text[..100] + "..." : Text;
                    throw new Xunit.Sdk.XunitException($"The response is not JSON ({ex.Message}). It starts with: {start}");
                }
            }
        }

        """;

    public const string ResponseAssert =
        """
        namespace __NAMESPACE__.Infrastructure;

        /// <summary>Assertions on the status, headers and time of a response.</summary>
        public static class ResponseAssert
        {
            public static void IsSuccess(ApiResponse response)
            {
                if (response.StatusCode is < 200 or > 299)
                {
                    Assert.Fail($"Expected a 2xx status code but was {response.StatusCode}.");
                }
            }

            /// <summary>The body is valid JSON. As in Postman, the Content-Type header is not checked.</summary>
            public static void IsJson(ApiResponse response) => _ = response.Json;

            public static void HasHeader(string name, ApiResponse response)
            {
                if (response.Header(name) is null)
                {
                    Assert.Fail($"The header {name} is missing.");
                }
            }

            public static void HeaderEquals(string name, string expected, ApiResponse response)
            {
                HasHeader(name, response);
                Assert.Equal(expected, response.Header(name));
            }

            public static void HeaderContains(string name, string expected, ApiResponse response)
            {
                HasHeader(name, response);
                Assert.Contains(expected, response.Header(name)!);
            }

            public static void TimeBelow(double milliseconds, ApiResponse response)
            {
                if (response.Elapsed.TotalMilliseconds >= milliseconds)
                {
                    Assert.Fail($"Expected a response in less than {milliseconds} ms but it took {response.Elapsed.TotalMilliseconds:0} ms.");
                }
            }

            /// <summary>The response came in less time than the number of milliseconds in a variable.</summary>
            public static void TimeBelowVariable(string variable, ApiResponse response)
            {
                string? limit = response.Variables.Get(variable);
                if (!double.TryParse(limit, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double milliseconds))
                {
                    Assert.Fail($"The variable \"{variable}\" is \"{limit}\" and not a number of milliseconds.");
                }

                TimeBelow(milliseconds, response);
            }
        }

        """;

    public const string JsonAssert =
        """
        using System.Text.Json;

        namespace __NAMESPACE__.Infrastructure;

        /// <summary>How a number is compared with a limit.</summary>
        public enum Comparison
        {
            Above,
            AtLeast,
            Below,
            AtMost,
        }

        /// <summary>
        /// Assertions on JSON, compared by content: the order of properties and the formatting do not
        /// matter, numbers are compared by value. This is how Postman's <c>eql</c> compares.
        /// </summary>
        public static class JsonAssert
        {
            private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

            /// <summary>The value at <paramref name="path"/> equals <paramref name="expectedJson"/>.</summary>
            /// <param name="path">Property names (string) and array indexes (int), from the root.</param>
            public static void Equal(string expectedJson, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                using JsonDocument expected = JsonDocument.Parse(expectedJson);

                if (!JsonElement.DeepEquals(expected.RootElement, value))
                {
                    Assert.Fail($"{Describe(path)}: expected\n{Format(expected.RootElement)}\nbut was\n{Format(value)}");
                }
            }

            /// <summary>
            /// The value at <paramref name="path"/> equals a variable, as it was when the request was sent.
            /// Variables are text, so a number is compared by how it is written.
            /// </summary>
            public static void EqualsVariable(string variable, ApiResponse response, params object[] path)
            {
                string? expected = response.Variables.Get(variable);
                if (string.IsNullOrEmpty(expected))
                {
                    Assert.Fail($"{Describe(path)}: the variable \"{variable}\" to compare with has no value.");
                }

                Assert.Equal(expected, TextAt(response.Json, path));
            }

            /// <summary>The value at a path as text: a string without quotes, anything else as it is written in the JSON.</summary>
            public static string TextAt(JsonElement root, params object[] path)
            {
                JsonElement value = At(root, path);
                return value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
            }

            /// <summary>The value is a string, number, boolean, object, array or null.</summary>
            public static void IsType(string type, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                string kind = value.ValueKind switch
                {
                    JsonValueKind.String => "string",
                    JsonValueKind.Number => "number",
                    JsonValueKind.True or JsonValueKind.False => "boolean",
                    JsonValueKind.Object => "object",
                    JsonValueKind.Array => "array",
                    _ => "null",
                };

                if (kind != type)
                {
                    Assert.Fail($"{Describe(path)}: expected a {type} but was a {kind}: {Format(value)}");
                }
            }

            public static void HasProperty(string property, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(property, out _))
                {
                    Assert.Fail($"{Describe(path)}: expected the property \"{property}\" in {Format(value)}");
                }
            }

            /// <summary>The array or string has <paramref name="length"/> elements or characters.</summary>
            public static void Length(int length, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                int? actualLength = value.ValueKind switch
                {
                    JsonValueKind.Array => value.GetArrayLength(),
                    JsonValueKind.String => value.GetString()!.Length,
                    _ => null,
                };

                if (actualLength != length)
                {
                    Assert.Fail($"{Describe(path)}: expected length {length} but was {actualLength?.ToString() ?? "no length"}: {Format(value)}");
                }
            }

            /// <summary>The value is there and not null.</summary>
            public static void Exists(JsonElement actual, params object[] path)
            {
                if (!TryAt(actual, path, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
                {
                    Assert.Fail($"{Describe(path)}: expected a value but it is {(value.ValueKind == JsonValueKind.Null ? "null" : "missing")}.");
                }
            }

            /// <summary>The value is not null. A missing value passes, as undefined is not null in JavaScript.</summary>
            public static void NotNull(JsonElement actual, params object[] path)
            {
                if (TryAt(actual, path, out JsonElement value) && value.ValueKind == JsonValueKind.Null)
                {
                    Assert.Fail($"{Describe(path)}: expected a value that is not null.");
                }
            }

            /// <summary>The value is there. Null passes, as null is not undefined in JavaScript.</summary>
            public static void Defined(JsonElement actual, params object[] path)
            {
                if (!TryAt(actual, path, out _))
                {
                    Assert.Fail($"The response has no {Describe(path)}.");
                }
            }

            /// <summary>
            /// Whether the value is truthy in JavaScript: not missing, null, false, 0 or an empty string. A missing or null
            /// value earlier in the path fails, as reading a property of it does in JavaScript.
            /// </summary>
            public static bool IsTruthy(JsonElement actual, params object[] path) =>
                TryAt(actual, path, out JsonElement value) && value.ValueKind switch
                {
                    JsonValueKind.Null or JsonValueKind.False => false,
                    JsonValueKind.Number => value.GetDouble() != 0,
                    JsonValueKind.String => value.GetString()!.Length > 0,
                    _ => true,
                };

            /// <summary>
            /// The length of the array or string, or null for any other value, whose length is undefined in JavaScript.
            /// C# compares null as JavaScript compares undefined: only != is true. A missing value fails, as reading its
            /// length does in JavaScript.
            /// </summary>
            public static int? LengthOf(JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                return value.ValueKind switch
                {
                    JsonValueKind.Array => value.GetArrayLength(),
                    JsonValueKind.String => value.GetString()!.Length,
                    _ => null,
                };
            }

            /// <summary>The value is a whole number, as Number.isInteger in JavaScript.</summary>
            public static void IsInteger(JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                if (value.ValueKind != JsonValueKind.Number || !double.IsInteger(value.GetDouble()))
                {
                    Assert.Fail($"{Describe(path)}: expected a whole number but was {Format(value)}");
                }
            }

            /// <summary>There is no value: undefined in JavaScript. Null is a value.</summary>
            public static void Undefined(JsonElement actual, params object[] path)
            {
                if (TryAt(actual, path, out JsonElement value))
                {
                    Assert.Fail($"{Describe(path)}: expected no value but was {Format(value)}");
                }
            }

            /// <summary>The string contains the text, or the array has the value. Compared like Chai's include, with ===.</summary>
            /// <param name="expectedJson">A string, number, boolean or null as JSON.</param>
            public static void Includes(string expectedJson, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                using JsonDocument expected = JsonDocument.Parse(expectedJson);
                bool found = (value.ValueKind, expected.RootElement.ValueKind) switch
                {
                    (JsonValueKind.String, JsonValueKind.String) => value.GetString()!.Contains(expected.RootElement.GetString()!, StringComparison.Ordinal),
                    (JsonValueKind.Array, _) => value.EnumerateArray().Any(item => JsonElement.DeepEquals(item, expected.RootElement)),
                    _ => false,
                };

                if (!found)
                {
                    Assert.Fail($"{Describe(path)}: expected {Format(value)} to include {expectedJson}");
                }
            }

            /// <summary>The value is one of the values, each a string, number, boolean or null as JSON.</summary>
            public static void OneOf(string[] expectedJson, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                if (!expectedJson.Any(json => { using JsonDocument expected = JsonDocument.Parse(json); return JsonElement.DeepEquals(expected.RootElement, value); }))
                {
                    Assert.Fail($"{Describe(path)}: expected one of {string.Join(", ", expectedJson)} but was {Format(value)}");
                }
            }

            /// <summary>The string, array or object has at least one character, element or property.</summary>
            public static void NotEmpty(JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                int? count = value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString()!.Length,
                    JsonValueKind.Array => value.GetArrayLength(),
                    JsonValueKind.Object => value.EnumerateObject().Count(),
                    _ => null,
                };

                if (count is null or 0)
                {
                    Assert.Fail($"{Describe(path)}: expected a string, array or object that is not empty but was {Format(value)}");
                }
            }

            /// <summary>The number compares to <paramref name="limit"/>.</summary>
            public static void Compare(Comparison comparison, double limit, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                if (value.ValueKind != JsonValueKind.Number)
                {
                    Assert.Fail($"{Describe(path)}: expected a number but was {Format(value)}");
                }

                Check(comparison, limit, value.GetDouble(), Describe(path));
            }

            /// <summary>The length of the array or string compares to <paramref name="limit"/>.</summary>
            public static void CompareLength(Comparison comparison, double limit, JsonElement actual, params object[] path)
            {
                JsonElement value = At(actual, path);
                int? length = value.ValueKind switch
                {
                    JsonValueKind.Array => value.GetArrayLength(),
                    JsonValueKind.String => value.GetString()!.Length,
                    _ => null,
                };

                if (length is null)
                {
                    Assert.Fail($"{Describe(path)}: expected an array or a string but was {Format(value)}");
                }

                Check(comparison, limit, length.Value, $"the length of {Describe(path)}");
            }

            /// <summary>The value at a path, or a clear failure if the path does not exist.</summary>
            public static JsonElement At(JsonElement root, params object[] path)
            {
                JsonElement current = root;
                for (int i = 0; i < path.Length; i++)
                {
                    switch (path[i])
                    {
                        case string property when current.ValueKind == JsonValueKind.Object && current.TryGetProperty(property, out JsonElement next):
                            current = next;
                            break;

                        case int index when current.ValueKind == JsonValueKind.Array && index < current.GetArrayLength():
                            current = current[index];
                            break;

                        default:
                            Assert.Fail($"The response has no {Describe(path[..(i + 1)])}.");
                            break;
                    }
                }

                return current;
            }

            /// <summary>
            /// The value at a path, or false if the last property or index is missing: undefined in JavaScript.
            /// A missing or null value earlier in the path fails, as reading a property of it does in JavaScript.
            /// </summary>
            private static bool TryAt(JsonElement root, object[] path, out JsonElement value)
            {
                if (path.Length == 0)
                {
                    value = root;
                    return true;
                }

                value = default;
                JsonElement parent = At(root, path[..^1]);
                if (parent.ValueKind == JsonValueKind.Null)
                {
                    Assert.Fail($"{Describe(path[..^1])} is null.");
                }

                switch (path[^1])
                {
                    case string property when parent.ValueKind == JsonValueKind.Object:
                        return parent.TryGetProperty(property, out value);

                    case int index when parent.ValueKind == JsonValueKind.Array && index < parent.GetArrayLength():
                        value = parent[index];
                        return true;

                    default:
                        return false;
                }
            }

            private static void Check(Comparison comparison, double limit, double actual, string what)
            {
                (bool passed, string words) = comparison switch
                {
                    Comparison.Above => (actual > limit, "above"),
                    Comparison.AtLeast => (actual >= limit, "at least"),
                    Comparison.Below => (actual < limit, "below"),
                    _ => (actual <= limit, "at most"),
                };

                if (!passed)
                {
                    Assert.Fail($"{what}: expected {words} {limit} but was {actual}.");
                }
            }

            private static string Describe(object[] path) =>
                path.Length == 0
                    ? "response"
                    : string.Concat(path.Select((p, i) => p is int index ? $"[{index}]" : i == 0 ? $"{p}" : $".{p}"));

            private static string Format(JsonElement value) => JsonSerializer.Serialize(value, Indented);
        }

        """;

    public const string TextAssert =
        """
        namespace __NAMESPACE__.Infrastructure;

        /// <summary>Assertions on text.</summary>
        public static class TextAssert
        {
            /// <summary>
            /// The texts are equal when line breaks are ignored: \r\n, \r and \n count as the same.
            /// Exported Postman files often change the line breaks of an expected text.
            /// </summary>
            public static void Equal(string expected, string actual) =>
                Assert.Equal(expected.ReplaceLineEndings("\n"), actual.ReplaceLineEndings("\n"));
        }

        """;
}
