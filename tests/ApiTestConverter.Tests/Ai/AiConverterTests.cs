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

    private static TestSuite Suite(params TestRequest[] requests) =>
        new("Suite", [new TestGroup("Folder", requests, TestScripts.None)], [], TestScripts.None);

    private static TestRequest Request(string name) =>
        new(name, "GET", "{{baseUrl}}/api", [], null, TestAuth.None, new TestScripts(null, $"pm.test(\"Check {name}\", function () {{\n    pm.expect(isGood()).to.be.true;\n}});"));

    private static string Json(AiCheck[] checks, string helpers = "", AiNotConverted[]? notConverted = null) =>
        JsonSerializer.Serialize(new AiAnswer("", checks, helpers, notConverted ?? []), JsonSerializerOptions.Web);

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

            var errors = code.Split('\n')
                .Select((line, index) => (line, number: index + 1))
                .Where(l => l.line.Trim() == "Broken();")
                .Select(l => new BuildError("FolderTests.cs", l.number, "CS0103: Broken."))
                .ToList();
            return new BuildResult(errors.Count == 0, errors);
        }

        public async Task<IReadOnlyList<TestOutcome>> TestAsync(string directory, IReadOnlyList<string>? tests, CancellationToken cancellationToken = default)
        {
            Filters.Add(tests is null ? "all" : string.Join("|", tests));
            var code = await File.ReadAllTextAsync(Path.Combine(directory, "FolderTests.cs"), cancellationToken);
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
