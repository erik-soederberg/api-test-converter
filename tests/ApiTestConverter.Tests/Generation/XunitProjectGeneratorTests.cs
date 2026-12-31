using System.Text.Json;
using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Sources.Postman;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ApiTestConverter.Tests.Generation;

public class XunitProjectGeneratorTests
{
    private static readonly string DemoCollection =
        Path.Combine(AppContext.BaseDirectory, "TestData", "tickets.postman_collection.json");

    private static readonly string LocalEnvironment =
        Path.Combine(AppContext.BaseDirectory, "TestData", "environments", "local.postman_environment.json");

    private static readonly string TestEnvironment =
        Path.Combine(AppContext.BaseDirectory, "TestData", "environments", "test.postman_environment.json");

    private readonly XunitProjectGenerator _generator = new();

    // ----- The demo collection -----

    [Fact]
    public async Task Demo_project_has_base_structure_and_one_class_per_folder()
    {
        var project = await GenerateDemoAsync();

        Assert.Equal("ApiTestConverterDemoTickets.Tests", project.Name);
        Assert.Equal(5, project.ClassCount);
        Assert.Equal(
            new[]
            {
                "ApiTestConverterDemoTickets.Tests.csproj", "Directory.Build.props",
                "appsettings.json", "appsettings.DemoLocal.json", "appsettings.DemoTest.json",
                "Infrastructure/ApiSettings.cs", "Infrastructure/ApiVariables.cs", "Infrastructure/ApiAuth.cs",
                "Infrastructure/AuthHandler.cs", "Infrastructure/ApiClientFixture.cs",
                "Infrastructure/ApiClientFixture.SharedRequests.cs", "Infrastructure/ApiCollection.cs",
                "Infrastructure/SourceOrderer.cs", "Infrastructure/ApiTestBase.cs", "Infrastructure/ApiResponse.cs", "Infrastructure/ResponseAssert.cs",
                "Infrastructure/JsonAssert.cs", "Infrastructure/TextAssert.cs",
                "AuthTests.cs", "HealthTests.cs", "TicketsTests.cs", "CommentsTests.cs", "UsersTests.cs",
                "conversion-report.md",
            },
            project.Files.Select(f => f.Path));
    }

    [Fact]
    public async Task Demo_project_has_one_test_per_request()
    {
        var project = await GenerateDemoAsync();

        var testMethods = CSharpFiles(project)
            .SelectMany(file => Parse(file).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(method => method.AttributeLists.SelectMany(list => list.Attributes).Any(a => a.Name.ToString() == "Fact"))
            .Select(method => method.Identifier.Text)
            .ToList();

        Assert.Equal(12, project.TestCount);
        Assert.Equal(12, testMethods.Count);
        Assert.Contains("Get_ticket_by_id", testMethods);
        Assert.Contains("Get_user_3", testMethods);
    }

    [Fact]
    public async Task Demo_project_has_no_syntax_errors()
    {
        var project = await GenerateDemoAsync();

        foreach (var file in CSharpFiles(project))
        {
            var errors = Parse(file).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
            Assert.True(!errors.Any(), $"{file.Path}: {string.Join("; ", errors)}");
        }
    }

    [Fact]
    public async Task Generated_files_have_lf_line_endings()
    {
        var project = await GenerateDemoAsync();

        Assert.DoesNotContain(project.Files, f => f.Content.Contains('\r', StringComparison.Ordinal));
    }

    [Fact]
    public async Task Test_classes_share_the_client_fixture()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        Assert.Contains("[Collection(ApiCollection.Name)]", tickets);
        Assert.Contains("public class TicketsTests(ApiClientFixture fixture) : ApiTestBase(fixture)", tickets);
    }

    [Fact]
    public async Task Client_accepts_any_content_type_unless_the_request_says_otherwise()
    {
        var project = await GenerateDemoAsync();

        Assert.Contains("Client.DefaultRequestHeaders.Accept.ParseAdd(\"*/*\");", Content(project, "Infrastructure/ApiClientFixture.cs"));
    }

    [Fact]
    public async Task Scripts_become_todo_comments_with_the_original_lines()
    {
        var project = await GenerateDemoAsync();
        var comments = Content(project, "CommentsTests.cs");

        Assert.Contains("// TODO: Pre-request script from the request is not converted:", comments);
        Assert.Contains("//   pm.sendRequest(", comments);
        Assert.True(project.TodoCount > 0);
    }

    [Fact]
    public async Task Json_body_gets_its_content_type_on_the_content()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        Assert.Contains("request.Content.Headers.TryAddWithoutValidation(\"Content-Type\"", tickets);
        Assert.DoesNotContain("request.Headers.TryAddWithoutValidation(\"Content-Type\"", tickets);
    }

    // ----- Rules (D1, D5, D6, D11, D13, D14) -----

    [Fact]
    public async Task Demo_checks_are_counted()
    {
        var project = await GenerateDemoAsync();

        // 29 checks in the demo collection: 25 by rules, 4 left for later (D9, D12 and the comment loop).
        Assert.Equal(25, project.CheckCount);
        Assert.Equal(4, project.UnconvertedCheckCount);
    }

    [Fact]
    public async Task All_checks_of_a_request_are_in_one_Assert_Multiple()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        Assert.Contains(
            """
                    Assert.Multiple(
                        Check("Status code is 200", () => Assert.Equal(200, response.StatusCode)),
                        Check("Id is 1", () => JsonAssert.Equal("1", response.Json, "id")),
            """.ReplaceLineEndings("\n"),
            tickets);
    }

    [Fact]
    public async Task Legacy_checks_are_converted()
    {
        var project = await GenerateDemoAsync();
        var health = Content(project, "HealthTests.cs");

        Assert.Contains("Check(\"Body says Healthy\", () => Assert.Contains(\"Healthy\", response.Text))", health);
        Assert.DoesNotContain("TODO", health);
    }

    [Fact]
    public void Presence_comparison_and_one_of_become_helper_calls()
    {
        var request = Request("A") with
        {
            Scripts = new TestScripts(null, """
                pm.test("Checks", () => {
                    pm.expect(pm.response.code).to.be.oneOf([200, 201]);
                    pm.response.to.be.json;
                    pm.expect(pm.response.json().id).to.exist;
                    pm.expect(pm.response.json().note).to.not.be.null;
                    pm.expect(pm.response.json().items).to.not.be.empty;
                    pm.expect(pm.response.json().total).to.be.above(0.5);
                    pm.expect(pm.response.json().items).to.have.length.of.at.least(1);
                    pm.expect(pm.response.json().code).to.match(/^"[A-Z]+\d"$/i);
                    pm.expect(pm.response.json().status).to.be.oneOf(["open", "closed"]);
                });
                """),
        };

        var project = _generator.Generate(Suite(request));
        var tests = Content(project, "FolderTests.cs");

        Assert.Contains("Assert.Contains(response.StatusCode, new[] { 200, 201 });", tests);
        Assert.Contains("ResponseAssert.IsJson(response);", tests);
        Assert.Contains("JsonAssert.Exists(response.Json, \"id\");", tests);
        Assert.Contains("JsonAssert.NotNull(response.Json, \"note\");", tests);
        Assert.Contains("JsonAssert.NotEmpty(response.Json, \"items\");", tests);
        Assert.Contains("JsonAssert.Compare(Comparison.Above, 0.5, response.Json, \"total\");", tests);
        Assert.Contains("JsonAssert.CompareLength(Comparison.AtLeast, 1, response.Json, \"items\");", tests);
        Assert.Contains("Assert.Matches(new Regex(@\"^\"\"[A-Z]+\\d\"\"$\", RegexOptions.ECMAScript | RegexOptions.IgnoreCase), JsonAssert.TextAt(response.Json, \"code\"));", tests);
        Assert.Contains("JsonAssert.OneOf([\"\\\"open\\\"\", \"\\\"closed\\\"\"], response.Json, \"status\");", tests);
        Assert.Equal(0, project.TodoCount);
        Assert.All(CSharpFiles(project), file => Assert.DoesNotContain(Parse(file).GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Check_under_if_runs_only_when_the_condition_is_true()
    {
        var request = Request("A") with
        {
            Scripts = new TestScripts(null, """
                if (pm.response.code === 200 && pm.response.json().items.length) {
                    pm.test("Has id", () => pm.expect(pm.response.json().items[0].id).to.exist);
                }
                """),
        };

        var tests = Content(_generator.Generate(Suite(request)), "FolderTests.cs");

        Assert.Contains(
            """
                        Check("Has id", () =>
                        {
                            if (response.StatusCode == 200 && JsonAssert.LengthOf(response.Json, "items") > 0)
                            {
                                JsonAssert.Exists(response.Json, "items", 0, "id");
                            }
                        }));
            """.ReplaceLineEndings("\n"),
            tests);
    }

    [Fact]
    public async Task Long_expected_json_is_a_formatted_constant()
    {
        var project = await GenerateDemoAsync();
        var users = Content(project, "UsersTests.cs");

        Assert.Contains("const string expected = \"\"\"", users);
        Assert.Contains("            \"name\": \"Anna Lund\",", users);
        Assert.Contains("JsonAssert.Equal(expected, response.Json)", users);
    }

    [Fact]
    public async Task Expected_text_is_compared_with_line_breaks_normalized()
    {
        var project = await GenerateDemoAsync();

        Assert.Contains("TextAssert.Equal(\"Ticket 1\\r\\nTitle:", Content(project, "TicketsTests.cs"));
    }

    [Fact]
    public async Task Only_what_is_not_converted_is_left_as_todo()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        Assert.Contains("// TODO: The rest of the test script from the request is not converted:", tickets);
        Assert.Contains("//   pm.test(\"Only open tickets\", function () {", tickets);
        Assert.DoesNotContain("//   pm.test(\"Status code is 200\"", tickets);
    }

    [Fact]
    public async Task Saving_the_token_in_the_token_request_is_left_to_the_fixture()
    {
        var project = await GenerateDemoAsync();
        var auth = Content(project, "AuthTests.cs");

        Assert.Contains("// Done once by ApiClientFixture: pm.collectionVariables.set(\"token\", json.access_token);", auth);
        Assert.DoesNotContain("TODO", auth);
    }

    // ----- Auth (D8) -----

    [Theory]
    [InlineData("AuthTests.cs", "ApiAuth.Basic(\"{{apiUser}}\", \"{{apiPassword}}\")")]
    [InlineData("HealthTests.cs", "ApiAuth.None")]
    [InlineData("TicketsTests.cs", "ApiAuth.Bearer(\"{{token}}\")")]
    [InlineData("UsersTests.cs", "ApiAuth.ApiKey(\"X-Api-Key\", \"{{apiKey}}\", ApiKeyLocation.Header)")]
    public async Task Each_request_gets_the_auth_of_its_level(string file, string expectedAuth)
    {
        var project = await GenerateDemoAsync();

        Assert.Contains($"using var response = await SendAsync(request, {expectedAuth});", Content(project, file));
    }

    [Fact]
    public void Api_key_in_the_query_string_is_kept()
    {
        var auth = Auth(TestAuthKind.ApiKey, ("key", "api_key"), ("value", "{{key}}"), ("in", "query"));

        var content = Content(_generator.Generate(Suite(Request("A") with { Auth = auth })), "FolderTests.cs");

        Assert.Contains("ApiAuth.ApiKey(\"api_key\", \"{{key}}\", ApiKeyLocation.Query)", content);
    }

    [Fact]
    public void Credential_written_directly_in_Postman_is_moved_to_a_variable()
    {
        var auth = Auth(TestAuthKind.Bearer, ("token", "abc123"));
        var suite = Suite(Request("A") with { Auth = auth }, Request("B") with { Auth = auth });

        var project = _generator.Generate(suite);

        Assert.DoesNotContain(project.Files, f => f.Content.Contains("abc123", StringComparison.Ordinal));
        Assert.Equal(2, CountOf("ApiAuth.Bearer(\"{{authToken}}\")", Content(project, "FolderTests.cs")));
        Assert.Equal("", Variables(project, "appsettings.json").GetProperty("authToken").GetString());
        Assert.Equal(new[] { "APITEST_AUTHTOKEN" }, project.SecretEnvironmentVariables);
    }

    [Fact]
    public void Unsupported_auth_and_body_become_todos()
    {
        var request = Request("Upload") with
        {
            Body = new TestBody(TestBodyKind.Unsupported, null, null, []),
            Auth = new TestAuth(TestAuthKind.Unsupported, "digest", new Dictionary<string, string>()),
        };

        var content = Content(_generator.Generate(Suite(request)), "FolderTests.cs");

        Assert.Contains("// TODO: The request body is of a kind that is not supported", content);
        Assert.Contains("// TODO: Auth of type \"digest\" is not supported.", content);
        Assert.Contains("SendAsync(request, ApiAuth.None)", content);
    }

    // ----- Token in the fixture (D4) -----

    [Fact]
    public async Task Fixture_fetches_the_bearer_token_once_with_the_token_request()
    {
        var project = await GenerateDemoAsync();
        var fixture = Content(project, "Infrastructure/ApiClientFixture.cs");

        Assert.Equal("Get token", project.TokenRequestName);
        Assert.Contains("Variables.Resolve(\"{{baseUrl}}/api/auth/token\")", fixture);
        Assert.Contains("await SendAsync(request, ApiAuth.Basic(\"{{apiUser}}\", \"{{apiPassword}}\"));", fixture);
        Assert.Contains("SaveFromJson(response, \"token\", \"Get token\", \"access_token\");", fixture);
    }

    [Fact]
    public void Without_a_token_request_the_fixture_gets_a_todo()
    {
        var project = _generator.Generate(Suite(Request("A") with { Auth = Auth(TestAuthKind.Bearer, ("token", "{{token}}")) }));
        var fixture = Content(project, "Infrastructure/ApiClientFixture.cs");

        Assert.Null(project.TokenRequestName);
        Assert.Contains("// TODO: No request was found that saves the Bearer token \"token\"", fixture);
        Assert.Contains("public Task InitializeAsync() => Task.CompletedTask;", fixture);
    }

    // ----- Variables between requests (D2, D4) -----

    [Fact]
    public async Task Request_that_others_depend_on_is_sent_once_by_the_fixture()
    {
        var project = await GenerateDemoAsync();
        var shared = Content(project, "Infrastructure/ApiClientFixture.SharedRequests.cs");

        Assert.Equal(new[] { "Create ticket" }, project.SharedRequestNames);
        Assert.Contains("return _createTicket ??= SendOnceAsync();", shared);
        Assert.Contains("Variables.Set(\"ticketTitle\", \"Demo ticket \" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());", shared);
        Assert.DoesNotContain("TODO", shared);
    }

    [Fact]
    public void Check_that_saves_a_variable_for_a_later_request_is_converted()
    {
        var create = Request("Create") with
        {
            Scripts = new TestScripts(null, """
                pm.test("Created", function () {
                    pm.response.to.have.status(201);
                    pm.collectionVariables.set("id", pm.response.json().id);
                });
                """),
        };
        var get = Request("Get") with { Url = "{{baseUrl}}/api/{{id}}" };

        var project = _generator.Generate(Suite(create, get));
        var tests = Content(project, "FolderTests.cs");

        Assert.Equal(new[] { "Create" }, project.SharedRequestNames);
        Assert.Contains("Check(\"Created\", () => Assert.Equal(201, response.StatusCode))", tests);
        Assert.Contains("// Done by the tests that need the value: pm.collectionVariables.set(\"id\", pm.response.json().id);", tests);
        Assert.Equal(0, project.TodoCount);
    }

    [Fact]
    public async Task Test_of_a_shared_request_checks_the_shared_response()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        Assert.Contains("var response = await Fixture.CreateTicketAsync();", tickets);
        Assert.Contains("JsonAssert.EqualsVariable(\"ticketTitle\", response, \"title\")", tickets);
        Assert.Contains("// Done by the tests that need the value: pm.collectionVariables.set(\"createdTicketId\", json.id);", tickets);
        Assert.DoesNotContain("HttpMethod(\"POST\")", tickets);
    }

    [Fact]
    public async Task Dependent_tests_fetch_the_value_before_their_request()
    {
        var project = await GenerateDemoAsync();
        var tickets = Content(project, "TicketsTests.cs");

        // Close created ticket and Delete created ticket.
        Assert.Equal(2, CountOf(
            "Fixture.SaveFromJson(await Fixture.CreateTicketAsync(), \"createdTicketId\", \"Create ticket\", \"id\");",
            tickets));
    }

    [Fact]
    public void Shared_request_can_need_another_shared_request()
    {
        var project = _generator.Generate(Suite(
            Request("Create user") with { Scripts = Saves("userId") },
            Request("Create order") with { Url = "{{baseUrl}}/users/{{userId}}/orders", Scripts = Saves("orderId") },
            Request("Get order") with { Url = "{{baseUrl}}/orders/{{orderId}}" }));
        var shared = Content(project, "Infrastructure/ApiClientFixture.SharedRequests.cs");

        Assert.Equal(new[] { "Create user", "Create order" }, project.SharedRequestNames);
        Assert.Contains("SaveFromJson(await CreateUserAsync(), \"userId\", \"Create user\", \"id\");", shared);
        Assert.DoesNotContain("Fixture.", shared);
        Assert.Contains("SaveFromJson(await Fixture.CreateOrderAsync(), \"orderId\"", Content(project, "FolderTests.cs"));
    }

    [Fact]
    public void Shared_request_names_are_valid_and_do_not_clash_with_the_fixture()
    {
        var project = _generator.Generate(Suite(
            Request("Send") with { Scripts = Saves("a") },
            Request("1st item") with { Scripts = Saves("b") },
            Request("Use") with { Url = "{{a}}/{{b}}" }));
        var shared = Assert.Single(project.Files, f => f.Path == "Infrastructure/ApiClientFixture.SharedRequests.cs");

        Assert.DoesNotContain(Parse(shared).GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain("Task<ApiResponse> SendAsync()", shared.Content);
    }

    [Fact]
    public void Without_dependencies_there_are_no_shared_requests()
    {
        var project = _generator.Generate(Suite(Request("A") with { Scripts = Saves("id") }));

        Assert.Empty(project.SharedRequestNames);
        Assert.DoesNotContain(project.Files, f => f.Path.Contains("SharedRequests", StringComparison.Ordinal));
        Assert.Contains("// Not needed, nothing in the collection reads the variable: pm.collectionVariables.set(\"id\", pm.response.json().id);", Content(project, "FolderTests.cs"));
        Assert.Equal(0, project.TodoCount);
    }

    [Theory]
    [InlineData("pre-request")]
    [InlineData("test")]
    public void Variable_that_a_later_script_reads_is_saved_for_that_request(string script)
    {
        // The script is not converted by the rules, but the AI's code reads the same variable.
        const string reads = "if (isReady()) { console.log(pm.collectionVariables.get(\"id\")); }";
        var reader = Request("B") with { Scripts = script == "test" ? new TestScripts(null, reads) : new TestScripts(reads, null) };

        var project = _generator.Generate(Suite(Request("A") with { Scripts = Saves("id") }, reader));
        var tests = Content(project, "FolderTests.cs");

        Assert.Equal(new[] { "A" }, project.SharedRequestNames);
        Assert.Contains("Fixture.SaveFromJson(await Fixture.AAsync(), \"id\", \"A\", \"id\");", tests);
        Assert.Contains("// Done by the tests that need the value: pm.collectionVariables.set(\"id\", pm.response.json().id);", tests);
    }

    [Fact]
    public void Saving_a_variable_that_a_script_may_read_by_a_computed_name_is_kept_as_todo()
    {
        var reader = Request("B") with { Scripts = new TestScripts("const name = \"id\"; console.log(pm.collectionVariables.get(name));", null) };

        var project = _generator.Generate(Suite(Request("A") with { Scripts = Saves("id") }, reader));

        Assert.Contains("// TODO: Test script from the request is not converted:", Content(project, "FolderTests.cs"));
    }

    // ----- Settings per environment (D15) -----

    [Fact]
    public async Task Each_environment_gets_its_own_settings_file()
    {
        var project = await GenerateDemoAsync();

        Assert.Equal(new[] { "DemoLocal", "DemoTest" }, project.Environments);
        Assert.Equal("http://localhost:5080", Variables(project, "appsettings.DemoLocal.json").GetProperty("baseUrl").GetString());
        Assert.Equal("http://localhost:5081", Variables(project, "appsettings.DemoTest.json").GetProperty("baseUrl").GetString());
    }

    [Fact]
    public async Task Base_settings_hold_collection_variables_and_the_default_environment()
    {
        var project = await GenerateDemoAsync();

        using var settings = JsonDocument.Parse(Content(project, "appsettings.json"));

        Assert.Equal("DemoLocal", settings.RootElement.GetProperty("Environment").GetString());
        Assert.Equal(
            new[] { "token", "createdTicketId", "setupTicketId" },
            settings.RootElement.GetProperty("Variables").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Secret_values_are_not_written_to_any_file()
    {
        var project = await GenerateDemoAsync();

        Assert.DoesNotContain(project.Files, f => f.Content.Contains("demo-password", StringComparison.Ordinal));
        Assert.DoesNotContain(project.Files, f => f.Content.Contains("demo-api-key", StringComparison.Ordinal));
        Assert.Equal("", Variables(project, "appsettings.DemoLocal.json").GetProperty("apiPassword").GetString());
        Assert.Equal(new[] { "APITEST_APIPASSWORD", "APITEST_APIKEY" }, project.SecretEnvironmentVariables);
    }

    [Fact]
    public void Without_environments_there_is_only_the_base_settings_file()
    {
        var project = _generator.Generate(Suite(Request("A")));

        Assert.Empty(project.Environments);
        Assert.Single(project.Files, f => f.Path.StartsWith("appsettings", StringComparison.Ordinal));
        Assert.DoesNotContain("\"Environment\"", Content(project, "appsettings.json"));
    }

    // ----- Names -----

    [Fact]
    public void Script_with_unicode_line_separator_stays_in_the_comment()
    {
        var script = $"pm.test(\"x\");{(char)0x2028}var injected = 1; */ }}";
        var project = _generator.Generate(Suite(Request("Request") with { Scripts = new TestScripts(null, script) }));

        var root = Parse(Assert.Single(project.Files, f => f.Path == "FolderTests.cs")).GetRoot();

        Assert.DoesNotContain(root.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v => v.Identifier.Text == "injected");
    }

    [Fact]
    public void Requests_with_the_same_name_get_unique_methods()
    {
        var project = _generator.Generate(Suite(Request("Get user"), Request("Get user")));

        var content = Content(project, "FolderTests.cs");

        Assert.Contains("public async Task Get_user()", content);
        Assert.Contains("public async Task Get_user_2()", content);
    }

    [Fact]
    public void Test_named_like_a_base_class_member_gets_another_name()
    {
        var project = _generator.Generate(Suite(Request("resolve"), Request("ToString")));

        var content = Content(project, "FolderTests.cs");

        Assert.Contains("public async Task Resolve_2()", content);
        Assert.Contains("public async Task ToString_2()", content);
    }

    [Fact]
    public void Environment_variable_name_is_upper_case_with_prefix()
    {
        Assert.Equal("APITEST_BASEURL", XunitProjectGenerator.EnvironmentVariableName("baseUrl"));
        Assert.Equal("APITEST_API_KEY", XunitProjectGenerator.EnvironmentVariableName("api-key"));
    }

    // ----- Checks for every request -----

    private const string CommonFile = "Infrastructure/ApiTestBase.CommonChecks.cs";

    [Fact]
    public void Checks_of_the_collection_are_written_once_and_called_by_every_test()
    {
        var own = Request("B") with { Scripts = new TestScripts(null, "pm.test(\"Status\", () => pm.response.to.have.status(200));") };
        var suite = Suite(Request("A"), own) with
        {
            Scripts = new TestScripts(null, "const max = Number(pm.variables.get(\"maxTime\"));\npm.test(`Below ${max} ms`, () => pm.expect(pm.response.responseTime).to.be.below(max));"),
        };

        var project = _generator.Generate(suite);
        var tests = Content(project, "FolderTests.cs");

        Assert.Contains(
            "Check(response.Variables.Resolve(\"Below {{maxTime}} ms\"), () => ResponseAssert.TimeBelowVariable(\"maxTime\", response)),",
            Content(project, CommonFile));
        Assert.Contains("        Assert.Multiple(CommonChecks(response));", tests);
        Assert.Contains("        Assert.Multiple([\n            .. CommonChecks(response),\n            Check(\"Status\", () => Assert.Equal(200, response.StatusCode)),\n        ]);", tests);
        Assert.DoesNotContain("TimeBelow", tests);
        Assert.Equal(0, project.TodoCount);
        Assert.All(CSharpFiles(project), file => Assert.DoesNotContain(Parse(file).GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error));

        // Postman runs the check for both requests, so the report counts it twice.
        Assert.Equal(new[] { "Below {{maxTime}} ms", "Below {{maxTime}} ms", "Status" }, project.Report.Requests.SelectMany(r => r.Checks).Select(c => c.Name));
    }

    [Fact]
    public void Name_with_braces_that_is_a_constant_is_not_resolved()
    {
        var suite = Suite(Request("A") with { Scripts = new TestScripts(null, "pm.test(\"Has {{id}}\", () => pm.response.to.have.status(200));") });

        Assert.Contains("Check(\"Has {{id}}\", () =>", Content(_generator.Generate(suite), "FolderTests.cs"));
    }

    [Fact]
    public async Task Without_a_collection_script_there_are_no_common_checks()
    {
        var project = await GenerateDemoAsync();

        Assert.DoesNotContain(project.Files, f => f.Path == CommonFile || f.Content.Contains("CommonChecks", StringComparison.Ordinal));
    }

    [Fact]
    public void What_is_left_of_the_collection_script_is_one_todo()
    {
        var suite = Suite(Request("A"), Request("B")) with { Scripts = new TestScripts(null, "log(pm.response.code);") };

        var project = _generator.Generate(suite);

        Assert.Equal(1, project.TodoCount);
        Assert.Contains("//   log(pm.response.code);", Content(project, CommonFile));
        Assert.DoesNotContain("CommonChecks", Content(project, "FolderTests.cs"));
        Assert.Empty(project.AiTasks);
    }

    // ----- Helpers -----

    private async Task<GeneratedProject> GenerateDemoAsync()
    {
        var suite = await new PostmanCollectionReader().ReadFileAsync(DemoCollection);
        var environments = new[]
        {
            await new PostmanEnvironmentReader().ReadFileAsync(LocalEnvironment),
            await new PostmanEnvironmentReader().ReadFileAsync(TestEnvironment),
        };

        return _generator.Generate(suite, environments);
    }

    private static TestSuite Suite(params TestRequest[] requests) =>
        new("Suite", [new TestGroup("Folder", requests, TestScripts.None)], [], TestScripts.None);

    private static TestRequest Request(string name) =>
        new(name, "GET", "{{baseUrl}}/api", [], null, TestAuth.None, TestScripts.None);

    /// <summary>A test script that saves "id" from the response.</summary>
    private static TestScripts Saves(string variable) =>
        new(null, $"pm.collectionVariables.set(\"{variable}\", pm.response.json().id);");

    private static TestAuth Auth(TestAuthKind kind, params (string Key, string Value)[] parameters) =>
        new(kind, kind.ToString().ToLowerInvariant(), parameters.ToDictionary(p => p.Key, p => p.Value));

    private static IEnumerable<GeneratedFile> CSharpFiles(GeneratedProject project) =>
        project.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.Ordinal));

    private static string Content(GeneratedProject project, string path) =>
        Assert.Single(project.Files, f => f.Path == path).Content;

    /// <summary>The "Variables" object of a settings file.</summary>
    private static JsonElement Variables(GeneratedProject project, string path) =>
        JsonDocument.Parse(Content(project, path)).RootElement.GetProperty("Variables").Clone();

    private static int CountOf(string value, string text) =>
        (text.Length - text.Replace(value, "", StringComparison.Ordinal).Length) / value.Length;

    /// <summary>Syntax only: checks that the code is valid C#, without compiling it.</summary>
    private static SyntaxTree Parse(GeneratedFile file) =>
        CSharpSyntaxTree.ParseText(file.Content, new CSharpParseOptions(LanguageVersion.Latest), file.Path);
}
