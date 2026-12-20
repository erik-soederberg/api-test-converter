using System.Text.Json;
using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Tests.Ai;

/// <summary>The flow with a fake AI and a fake dotnet command: no network and no builds.</summary>
public sealed class AiConverterTests : IDisposable
{
    private const string Good = "Assert.True(true);";
    private const string Bad = "Broken();";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "apitest-" + Guid.NewGuid().ToString("N"));
    private readonly FakeService _service = new();
    private readonly FakeRunner _runner = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    // ----- Build only -----

    [Fact]
    public async Task Good_answers_are_inserted_and_marked()
    {
        _service.Answer("A", Good, helpers: "static int Twice(int x) => x * 2;");
        _service.Answer("B", Good);

        var result = await ConvertAsync();

        Assert.Equal(2, result.Project.AiCheckCount);
        Assert.Equal(0, result.Project.UnconvertedCheckCount);
        Assert.Equal(0, result.Project.TodoCount);
        Assert.True(result.Builds);
        Assert.Equal(TestRunStatus.NotRequested, result.TestRun);
        Assert.Equal(2, _service.Prompts.Count);
        Assert.Equal(1, _runner.Builds);
        Assert.Equal(0, _runner.Runs);

        var code = Written();
        Assert.Contains("// Converted by AI. Review it against the Postman script.", code);
        Assert.Contains("Check(\"Check A\", () =>", code);
        Assert.Contains("        static int Twice(int x) => x * 2;", code);
        Assert.DoesNotContain("isGood", code);
    }

    [Fact]
    public async Task Answer_that_does_not_build_is_tried_once_more_with_the_error()
    {
        _service.Answer("A", Bad);
        _service.Answer("A", Good);
        _service.Answer("B", Good);

        var result = await ConvertAsync();

        Assert.Equal(2, result.Project.AiCheckCount);
        Assert.Equal(3, _service.Prompts.Count);

        var retry = _service.Prompts[^1];
        Assert.Contains("<request_name>\nA\n", retry.User);
        Assert.Contains("CS0103: Broken. In the line: Broken();", retry.User);
        Assert.Contains("<previous_answer>", retry.User);
    }

    [Fact]
    public async Task Answer_that_fails_twice_becomes_todo_and_the_others_are_kept()
    {
        _service.Answer("A", Bad);
        _service.Answer("A", Bad);
        _service.Answer("B", Good);

        var result = await ConvertAsync();

        Assert.True(result.Builds);
        Assert.Equal(1, result.Project.AiCheckCount);
        Assert.Equal(1, result.Project.UnconvertedCheckCount);
        Assert.Equal(3, _service.Prompts.Count);
        Assert.Contains("// TODO: The AI did not convert this test. Build error: CS0103: Broken.", Written());
        Assert.Contains("//   pm.test(\"Check A\", function () {", Written());
    }

    [Fact]
    public async Task Build_errors_that_cannot_be_connected_to_an_answer_end_with_the_project_without_ai()
    {
        _service.Answer("A", Good);
        _service.Answer("B", Good);
        _runner.BuildResult = code => code.Contains("Converted by AI", StringComparison.Ordinal) ? new BuildResult(false, []) : new BuildResult(true, []);

        var result = await ConvertAsync();

        Assert.True(result.Builds);
        Assert.Equal(0, result.Project.AiCheckCount);
        Assert.Equal(4, _service.Prompts.Count);
    }

    [Theory]
    [InlineData("not json", "does not follow the JSON format")]
    [InlineData("{\"setup\":\"\",\"checks\":[],\"helpers\":\"\",\"notConverted\":[]}", "\"Check A\" is missing")]
    [InlineData("{\"setup\":\"\",\"checks\":[{\"name\":\"Check A\",\"body\":\"System.IO.File.Delete(\\\"x\\\");\"}],\"helpers\":\"\",\"notConverted\":[]}", "may not use")]
    public async Task Invalid_answer_is_never_built_and_is_tried_once_more(string reply, string problem)
    {
        _service.Reply("A", reply);
        _service.Answer("A", Good);
        _service.Answer("B", Good);

        var result = await ConvertAsync();

        Assert.Equal(2, result.Project.AiCheckCount);
        Assert.Contains(problem, _service.Prompts[^1].User);
    }

    [Fact]
    public async Task What_the_ai_gives_up_on_becomes_todo_with_the_reason()
    {
        _service.Reply("A", Json([], notConverted: [new("Check A", "isGood is not defined.")]));
        _service.Answer("B", Good);

        var result = await ConvertAsync();

        Assert.Equal(1, result.Project.UnconvertedCheckCount);
        Assert.Equal(2, _service.Prompts.Count);
        Assert.Contains("// TODO: The AI did not convert \"Check A\". isGood is not defined.", Written());
    }

    [Fact]
    public async Task Declined_request_becomes_todo_and_is_not_sent_again()
    {
        _service.Reply("A", null);
        _service.Answer("B", Good);

        var result = await ConvertAsync();

        Assert.Equal(1, result.Project.AiCheckCount);
        Assert.Equal(2, _service.Prompts.Count);
        Assert.Contains("The AI declined to answer.", Written());
    }

    [Fact]
    public async Task Service_error_gives_the_project_from_the_rules()
    {
        _service.Error = "No credentials.";

        var result = await ConvertAsync();

        Assert.Equal("No credentials.", result.ServiceError);
        Assert.True(result.Builds);
        Assert.Equal(0, result.Project.AiCheckCount);
        Assert.Single(_service.Prompts);
    }

    [Fact]
    public async Task Output_folder_with_files_stops_before_the_ai_is_asked()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "mine.txt"), "");

        await Assert.ThrowsAsync<IOException>(() => ConvertAsync());

        Assert.Empty(_service.Prompts);
    }

    // ----- With --run -----

    [Fact]
    public async Task Check_that_fails_when_it_is_run_is_tried_once_more_and_only_that_test_is_run_again()
    {
        _service.Answer("A", "Wrong();");
        _service.Answer("A", Good);
        _service.Answer("B", Good);

        var result = await ConvertAsync(run: true);

        Assert.Equal(TestRunStatus.Done, result.TestRun);
        Assert.Equal(2, result.Project.AiCheckCount);
        Assert.Contains("The check \"Check A\" failed when it was run: expected 1", _service.Prompts[^1].User);
        Assert.Equal(new[] { "all", "FolderTests.A" }, _runner.Filters);
    }

    [Fact]
    public async Task Every_answer_gets_a_second_attempt_also_when_another_one_stopped_the_first_run()
    {
        _service.Answer("A", Bad);
        _service.Answer("A", Good);
        _service.Answer("B", "WrongB();");
        _service.Answer("B", Good);

        var result = await ConvertAsync(run: true);

        Assert.Equal(2, result.Project.AiCheckCount);
        Assert.Equal(4, _service.Prompts.Count);
        Assert.Equal(new[] { "all", "FolderTests.B" }, _runner.Filters);
    }

    [Fact]
    public async Task Answers_are_run_also_when_another_one_never_builds()
    {
        _service.Answer("A", Bad);
        _service.Answer("B", Good);

        var result = await ConvertAsync(run: true);

        Assert.Equal(TestRunStatus.Done, result.TestRun);
        Assert.Equal(1, result.Project.AiCheckCount);
        Assert.Equal(new[] { "all" }, _runner.Filters);
    }

    [Fact]
    public async Task Check_that_fails_twice_when_it_is_run_becomes_todo()
    {
        _service.Answer("A", "Wrong();");
        _service.Answer("A", "Wrong(2);");
        _service.Answer("B", Good);

        var result = await ConvertAsync(run: true);

        Assert.True(result.Builds);
        Assert.Equal(1, result.Project.AiCheckCount);
        Assert.Equal(3, _service.Prompts.Count);
        Assert.Contains("// TODO: The AI did not convert \"Check A\". The converted check failed when it was run: expected 1", Written());
        Assert.DoesNotContain("Wrong(", Written());
    }

    [Fact]
    public async Task When_every_test_fails_the_answers_are_kept()
    {
        _service.Answer("A", Good);
        _service.Answer("B", Good);
        _runner.ApiIsDown = true;

        var result = await ConvertAsync(run: true);

        Assert.Equal(TestRunStatus.NotPossible, result.TestRun);
        Assert.Equal(2, result.Project.AiCheckCount);
        Assert.Equal(2, _service.Prompts.Count);
    }

    // ----- Requests that the fixture sends -----

    [Fact]
    public async Task Pre_request_script_of_a_shared_request_is_converted_in_the_fixture()
    {
        _service.Reply("Create", Json([], setup: "Fixture.Variables.Set(\"title\", Resolve(\"{{prefix}}-1\"));"));

        var result = await ConvertAsync(suite: SharedSuite());

        var prompt = Assert.Single(_service.Prompts).User;
        Assert.Contains("<pre_request_script>\npm.environment.set(\"title\", makeTitle());", prompt);
        Assert.Contains("<fixture_method>", prompt);
        Assert.Contains("public Task<ApiResponse> CreateAsync()", prompt);

        Assert.Contains("            // Converted by AI. Review it against the Postman script.\n            Fixture.Variables.Set(\"title\"", WrittenShared());
        Assert.Contains("private ApiClientFixture Fixture => this;", WrittenShared());
        Assert.DoesNotContain("TODO", WrittenShared());
        Assert.DoesNotContain("title", Written());
        Assert.Equal(0, result.Project.TodoCount);
        Assert.DoesNotContain("Pre-request script", result.Project.Report.ToMarkdown());
    }

    [Fact]
    public async Task Build_error_in_the_fixture_is_sent_back_for_the_right_request()
    {
        _service.Reply("Create", Json([], setup: Bad));
        _service.Reply("Create", Json([], setup: "Fixture.Variables.Set(\"title\", \"x\");"));
        _service.Answer("B", Good);

        var result = await ConvertAsync(suite: SharedSuite(Request("B")));

        Assert.True(result.Builds);
        Assert.Equal(3, _service.Prompts.Count);
        Assert.Contains("<request_name>\nCreate\n", _service.Prompts[^1].User);
        Assert.Contains("CS0103: Broken. In the line: Broken();", _service.Prompts[^1].User);
        Assert.Equal(1, result.Project.AiCheckCount);
        Assert.DoesNotContain("Broken", WrittenShared());
    }

    [Fact]
    public async Task Report_only_says_that_the_ai_did_not_convert_it_if_the_ai_replied()
    {
        _service.Reply("Create", Json([], notConverted: [new("makeTitle()", "It is not defined.")]));
        var asked = await ConvertAsync(suite: SharedSuite());

        Directory.Delete(_directory, recursive: true);
        _service.Error = "No connection.";
        var notAsked = await ConvertAsync(suite: SharedSuite());

        Assert.Contains("Saves a variable. The AI did not convert it either", asked.Project.Report.ToMarkdown());
        Assert.Contains("Saves a variable", notAsked.Project.Report.ToMarkdown());
        Assert.DoesNotContain("did not convert it either", notAsked.Project.Report.ToMarkdown());
    }

    // ----- Checks for every request -----

    private const string Common = "Every request in the collection";

    [Fact]
    public async Task Collection_script_is_asked_about_once_and_counted_for_every_request()
    {
        _service.Reply(Common, Json([new("Common", Good)]));

        var result = await ConvertAsync(suite: CommonSuite());

        Assert.Single(_service.Prompts);
        Assert.Equal(3, result.Project.AiCheckCount);
        Assert.Equal(0, result.Project.UnconvertedCheckCount);
        Assert.Equal(0, result.Project.TodoCount);
        Assert.Contains("Check(\"Common\", () =>", WrittenCommon());
        Assert.Equal(3, Written().Split("Assert.Multiple(CommonChecks(response));").Length - 1);
    }

    [Fact]
    public async Task Build_error_in_the_common_checks_is_sent_back()
    {
        _service.Reply(Common, Json([new("Common", Bad)]));
        _service.Reply(Common, Json([new("Common", Good)]));

        var result = await ConvertAsync(suite: CommonSuite());

        Assert.Equal(2, _service.Prompts.Count);
        Assert.Contains("CS0103: Broken. In the line: Broken();", _service.Prompts[^1].User);
        Assert.Equal(3, result.Project.AiCheckCount);
    }

    [Fact]
    public async Task Common_check_that_fails_in_every_test_is_tried_again_and_then_left_as_todo()
    {
        _service.Reply(Common, Json([new("Common", "Wrong();")]));

        var result = await ConvertAsync(run: true, suite: CommonSuite());

        // Every test fails, but only because of this check. It is not the API that is down.
        Assert.Equal(TestRunStatus.Done, result.TestRun);
        Assert.Equal(new[] { "all", "all" }, _runner.Filters);
        Assert.Equal(2, _service.Prompts.Count);
        Assert.Contains("The check \"Common\" failed when it was run: expected 1", _service.Prompts[^1].User);
        Assert.Equal(3, result.Project.UnconvertedCheckCount);
        Assert.DoesNotContain("Wrong();", WrittenCommon());
    }

    // ----- Secrets -----

    [Fact]
    public async Task Secrets_in_scripts_are_not_written_to_the_todo_comments()
    {
        _service.Error = "Not used.";
        var request = Request("A") with { Scripts = new TestScripts("login({ password: \"hunter\" });", null) };

        await ConvertAsync(suite: Suite(request));

        Assert.Contains("//   login({ password: \"<secret>\" });", Written());
        Assert.DoesNotContain("hunter", Written());
    }

    // ----- Helpers -----

    private Task<AiResult> ConvertAsync(bool run = false, TestSuite? suite = null) =>
        new AiConverter(_service, _runner).ConvertAsync(suite ?? Suite(Request("A"), Request("B"), Request("C") with { Scripts = TestScripts.None }), [], _directory, runTests: run);

    private string Written() => File.ReadAllText(Path.Combine(_directory, "FolderTests.cs"));

    private string WrittenShared() => File.ReadAllText(Path.Combine(_directory, "Infrastructure", SharedRequestCode.FileName));

    private string WrittenCommon() => File.ReadAllText(Path.Combine(_directory, "Infrastructure", FakeRunner.CommonFile));

    /// <summary>Three requests, and a check for all of them that the rules cannot convert.</summary>
    private static TestSuite CommonSuite() =>
        Suite([.. new[] { "A", "B", "C" }.Select(name => Request(name) with { Scripts = TestScripts.None })])
            with { Scripts = new TestScripts(null, "pm.test(\"Common\", function () { pm.expect(isGood()).to.be.true; });") };

    /// <summary>"Get" needs the id from "Create", whose pre-request script the rules cannot convert.</summary>
    private static TestSuite SharedSuite(params TestRequest[] more) => Suite(
    [
        new("Create", "POST", "{{baseUrl}}/api?title={{title}}", [], null, TestAuth.None, new TestScripts(
            "pm.environment.set(\"title\", makeTitle());",
            "pm.environment.set(\"id\", pm.response.json().id);")),
        new("Get", "GET", "{{baseUrl}}/api/{{id}}", [], null, TestAuth.None, TestScripts.None),
        .. more,
    ]);

    private static TestSuite Suite(params TestRequest[] requests) =>
        new("Suite", [new TestGroup("Folder", requests, TestScripts.None)], [], TestScripts.None);

    private static TestRequest Request(string name) =>
        new(name, "GET", "{{baseUrl}}/api", [], null, TestAuth.None, new TestScripts(null, $"pm.test(\"Check {name}\", function () {{\n    pm.expect(isGood()).to.be.true;\n}});"));

    private static string Json(AiCheck[] checks, string helpers = "", AiNotConverted[]? notConverted = null, string setup = "") =>
        JsonSerializer.Serialize(new AiAnswer(setup, checks, helpers, notConverted ?? []), JsonSerializerOptions.Web);

    /// <summary>Gives the prepared replies for each request, in order.</summary>
    private sealed class FakeService : IAiService
    {
        private readonly Dictionary<string, Queue<string?>> _replies = [];

        public List<AiPrompt> Prompts { get; } = [];

        public string? Error { get; set; }

        public void Answer(string request, string body, string helpers = "") =>
            Reply(request, Json([new($"Check {request}", body)], helpers));

        public void Reply(string request, string? text)
        {
            _replies.TryAdd(request, new Queue<string?>());
            _replies[request].Enqueue(text);
        }

        public Task<AiReply> AskAsync(AiPrompt prompt, CancellationToken cancellationToken = default)
        {
            Prompts.Add(prompt);
            if (Error is not null)
            {
                throw new AiServiceException(Error);
            }

            // The last reply is repeated, as a model that does not learn.
            var replies = _replies.Single(r => prompt.User.Contains($"<request_name>\n{r.Key}\n", StringComparison.Ordinal)).Value;
            var text = replies.Count > 1 ? replies.Dequeue() : replies.Peek();
            return Task.FromResult(new AiReply(text, "fake", new AiUsage(10, 0, 5)));
        }
    }

    /// <summary>"Broken();" does not compile, and a check with "Wrong" fails.</summary>
    private sealed class FakeRunner : IProjectRunner
    {
        public const string CommonFile = "ApiTestBase.CommonChecks.cs";

        public int Builds { get; private set; }

        public int Runs => Filters.Count;

        public List<string> Filters { get; } = [];

        public bool ApiIsDown { get; set; }

        public Func<string, BuildResult>? BuildResult { get; set; }

        public async Task<BuildResult> BuildAsync(string directory, CancellationToken cancellationToken = default)
        {
            Builds++;
            var code = await File.ReadAllTextAsync(Path.Combine(directory, "FolderTests.cs"), cancellationToken);
            if (BuildResult is not null)
            {
                return BuildResult(code);
            }

            var errors = ErrorsIn("FolderTests.cs", code);
            foreach (var file in new[] { SharedRequestCode.FileName, CommonFile })
            {
                errors.AddRange(ErrorsIn(file, ReadIfExists(directory, file)));
            }

            return new BuildResult(errors.Count == 0, errors);
        }

        private static string ReadIfExists(string directory, string file)
        {
            var path = Path.Combine(directory, "Infrastructure", file);
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }

        private static List<BuildError> ErrorsIn(string file, string code) =>
            code.Split('\n')
                .Select((line, index) => (line, number: index + 1))
                .Where(l => l.line.Trim() == "Broken();")
                .Select(l => new BuildError(file, l.number, "CS0103: Broken."))
                .ToList();

        public async Task<IReadOnlyList<TestOutcome>> TestAsync(string directory, IReadOnlyList<string>? tests, CancellationToken cancellationToken = default)
        {
            Filters.Add(tests is null ? "all" : string.Join("|", tests));
            var code = await File.ReadAllTextAsync(Path.Combine(directory, "FolderTests.cs"), cancellationToken);
            if (ReadIfExists(directory, CommonFile).Contains("            Wrong();", StringComparison.Ordinal))
            {
                return new[] { "A", "B", "C" }.Select(name => new TestOutcome($"Suite.Tests.FolderTests.{name}", false, "Common: expected 1")).ToList();
            }

            return new[] { "A", "B", "C" }
                .Select(name => (Id: $"FolderTests.{name}", Name: name, Wrong: code.Contains(name == "A" ? "Wrong(" : $"Wrong{name}(", StringComparison.Ordinal)))
                .Where(test => tests is null || tests.Contains(test.Id))
                .Select(test => new TestOutcome(
                    "Suite.Tests." + test.Id,
                    !ApiIsDown && !test.Wrong,
                    ApiIsDown ? "Connection refused" : test.Wrong ? "Multiple failures\n---- Check " + test.Name + ": expected 1\n---- Other: x" : ""))
                .ToList();
        }
    }
}
