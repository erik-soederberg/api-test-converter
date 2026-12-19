using System.Text.Json;
using ApiTestConverter.Core.Ai;

namespace ApiTestConverter.Tests.Ai;

public class AiAnswerTests
{
    private static readonly AiTask Task = new("Get order", "OrdersTests", "Get_order", "", null, "...", ["Sorted", "Has total"], 1, 10);

    [Fact]
    public void Answer_is_read_from_json()
    {
        var answer = AiAnswer.Parse(
            """
            {
              "setup": "",
              "checks": [{ "name": "Sorted", "body": "Assert.True(true);" }],
              "helpers": "",
              "notConverted": [{ "source": "Has total", "reason": "Unknown function." }]
            }
            """);

        Assert.Equal(new AiCheck("Sorted", "Assert.True(true);"), Assert.Single(answer.Checks));
        Assert.Equal(new AiNotConverted("Has total", "Unknown function."), Assert.Single(answer.NotConverted));
        Assert.Empty(answer.ProblemsFor(Task));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("Here is the code:")]
    [InlineData("{ \"setup\": null, \"checks\": [], \"helpers\": \"\", \"notConverted\": [] }")]
    [InlineData("{ \"setup\": \"\", \"checks\": [], \"helpers\": \"\", \"notConverted\": [], \"extra\": 1 }")]
    public void Answer_in_another_format_is_rejected(string json)
    {
        Assert.Throws<JsonException>(() => AiAnswer.Parse(json));
    }

    [Fact]
    public void Schema_requires_every_property_and_allows_no_others()
    {
        using var schema = JsonDocument.Parse(AiAnswer.JsonSchema);
        var properties = schema.RootElement.GetProperty("properties");

        AssertStrict(schema.RootElement);
        AssertStrict(properties.GetProperty("checks").GetProperty("items"));
        AssertStrict(properties.GetProperty("notConverted").GetProperty("items"));

        // The same names as the record that the answer is read into.
        var names = typeof(AiAnswer).GetConstructors().Single(c => c.GetParameters().Length > 1).GetParameters().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name!));
        Assert.Equal(names, properties.EnumerateObject().Select(p => p.Name));

        static void AssertStrict(JsonElement item)
        {
            Assert.False(item.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal(
                item.GetProperty("properties").EnumerateObject().Select(p => p.Name),
                item.GetProperty("required").EnumerateArray().Select(p => p.GetString()));
        }
    }

    [Fact]
    public void Forgotten_invented_and_empty_checks_are_problems()
    {
        var answer = new AiAnswer("", [new("Sorted", " "), new("Invented", "x();")], "", []);

        var problems = answer.ProblemsFor(Task);

        Assert.Equal(3, problems.Count);
        Assert.Contains(problems, p => p.Contains("\"Has total\" is missing", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("\"Invented\" does not exist", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("\"Sorted\" has no code", StringComparison.Ordinal));
    }

    [Fact]
    public void Check_that_is_both_converted_and_not_converted_is_a_problem()
    {
        var answer = new AiAnswer("", [new("Sorted", "x();"), new("Has total", "x();")], "", [new("Sorted", "No.")]);

        Assert.Contains("is answered 2 times", Assert.Single(answer.ProblemsFor(Task)));
    }

    [Fact]
    public void Forgotten_pre_request_script_is_a_problem()
    {
        var task = Task with { PreRequestScript = "pm.sendRequest(...)", TestScript = null, CheckNames = [] };

        Assert.Contains("pre-request script is missing", Assert.Single(new AiAnswer("", [], "", []).ProblemsFor(task)));
        Assert.Empty(new AiAnswer("await X();", [], "", []).ProblemsFor(task));
    }
}
