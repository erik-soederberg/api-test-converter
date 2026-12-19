using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Rules;

namespace ApiTestConverter.Tests.Rules;

public class VariableFlowTests
{
    private const string SavesId = "const json = pm.response.json();\npm.collectionVariables.set(\"id\", json.data.id);";

    [Fact]
    public void Request_that_uses_a_saved_variable_needs_the_request_that_saved_it()
    {
        var create = Request("Create", test: SavesId);
        var get = Request("Get", url: "{{baseUrl}}/{{id}}");

        var flow = Analyze(create, get);

        var need = Assert.Single(flow.NeedsOf(get));
        Assert.Same(create, need.Producer);
        Assert.Equal("data.id", need.Variable.Path.ToString());
        Assert.Same(create, Assert.Single(flow.Producers));
        Assert.Equal(new[] { "id" }, flow.SharedBy(create));
        Assert.Empty(flow.NeedsOf(create));
    }

    [Fact]
    public void Variable_that_is_only_used_in_a_check_is_also_a_need()
    {
        var get = Request("Get", test: "pm.test(\"Id\", function () { pm.expect(pm.response.json().id).to.eql(pm.variables.get(\"id\")); });");

        Assert.Single(Analyze(Request("Create", test: SavesId), get).NeedsOf(get));
    }

    [Fact]
    public void Nearest_earlier_request_wins()
    {
        var first = Request("First", test: SavesId);
        var second = Request("Second", test: SavesId);
        var get = Request("Get", url: "{{id}}");
        var later = Request("Later", test: SavesId);

        Assert.Same(second, Assert.Single(Analyze(first, second, get, later).NeedsOf(get)).Producer);
    }

    [Fact]
    public void Later_request_is_not_a_producer()
    {
        var get = Request("Get", url: "{{id}}");

        var flow = Analyze(get, Request("Create", test: SavesId));

        Assert.Empty(flow.NeedsOf(get));
        Assert.Empty(flow.Producers);
    }

    [Fact]
    public void Value_that_cannot_be_followed_hides_the_earlier_value()
    {
        var get = Request("Get", url: "{{id}}");

        var flow = Analyze(Request("Create", test: SavesId), Request("Change", test: "pm.collectionVariables.set(\"id\", compute());"), get);

        Assert.Empty(flow.NeedsOf(get));
    }

    [Fact]
    public void Variable_set_by_the_own_pre_request_script_is_not_a_need()
    {
        var get = Request("Get", url: "{{id}}", preRequest: "pm.variables.set(\"id\", 1);");

        Assert.Empty(Analyze(Request("Create", test: SavesId), get).NeedsOf(get));
    }

    [Fact]
    public void Requests_with_the_same_content_are_kept_apart()
    {
        var first = Request("Create", test: SavesId);
        var second = Request("Create", test: SavesId);

        var flow = Analyze(first, Request("Get", url: "{{id}}"), second);

        Assert.Same(first, Assert.Single(flow.Producers));
        Assert.Empty(flow.SharedBy(second));
    }

    private static VariableFlow Analyze(params TestRequest[] requests) =>
        VariableFlow.Analyze(new TestSuite("Suite", [new TestGroup("Folder", requests, TestScripts.None)], [], TestScripts.None));

    private static TestRequest Request(string name, string url = "{{baseUrl}}", string? test = null, string? preRequest = null) =>
        new(name, "GET", url, [], null, TestAuth.None, new TestScripts(preRequest, test));
}
