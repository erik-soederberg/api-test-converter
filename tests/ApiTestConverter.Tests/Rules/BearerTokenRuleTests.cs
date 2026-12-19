using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Rules;
using ApiTestConverter.Core.Sources.Postman;

namespace ApiTestConverter.Tests.Rules;

public class BearerTokenRuleTests
{
    private static readonly string DemoCollection =
        Path.Combine(AppContext.BaseDirectory, "TestData", "tickets.postman_collection.json");

    [Fact]
    public async Task Demo_token_comes_from_Get_token()
    {
        var suite = await new PostmanCollectionReader().ReadFileAsync(DemoCollection);

        var source = BearerTokenRule.Find(suite);

        Assert.NotNull(source);
        Assert.Equal("Get token", source.Request.Name);
        Assert.Equal("token", source.Variable);
        Assert.Equal("access_token", source.JsonPath.ToString());
    }

    [Theory]
    [InlineData("const json = pm.response.json();\npm.collectionVariables.set(\"token\", json.access_token);", "access_token")]
    [InlineData("let body = pm.response.json();\npm.environment.set('token', body.data.token);", "data.token")]
    [InlineData("pm.globals.set(\"token\", pm.response.json().jwt);", "jwt")]
    [InlineData("pm.variables.set(\"token\", pm.response.json().access_token)", "access_token")]
    [InlineData("postman.setEnvironmentVariable(\"token\", JSON.parse(responseBody).access_token);", "access_token")]
    [InlineData("var data = JSON.parse(responseBody);\npostman.setGlobalVariable(\"token\", data.token);", "token")]
    public void Recognized_ways_to_save_the_token(string script, string expectedPath)
    {
        var source = BearerTokenRule.Find(SuiteWithTokenScript(script));

        Assert.NotNull(source);
        Assert.Equal(expectedPath, source.JsonPath.ToString());
    }

    [Theory]
    [InlineData("pm.collectionVariables.set(\"other\", pm.response.json().access_token);")]
    [InlineData("pm.collectionVariables.set(\"token\", \"hard-coded\");")]
    [InlineData("pm.collectionVariables.set(\"token\", notTheResponse.access_token);")]
    [InlineData("pm.collectionVariables.set(\"token\", pm.response.headers.get(\"X-Token\"));")]
    public void Scripts_that_do_not_save_the_token_from_the_json_response_are_not_recognized(string script)
    {
        Assert.Null(BearerTokenRule.Find(SuiteWithTokenScript(script)));
    }

    [Fact]
    public void Without_bearer_auth_there_is_no_token_source()
    {
        var login = Request("Login", TestAuth.None, "pm.collectionVariables.set(\"token\", pm.response.json().token);");
        var suite = new TestSuite("Suite", [new TestGroup("Folder", [login], TestScripts.None)], [], TestScripts.None);

        Assert.Null(BearerTokenRule.BearerVariable(suite));
        Assert.Null(BearerTokenRule.Find(suite));
    }

    [Fact]
    public void Bearer_variable_is_the_one_used_most()
    {
        var suite = new TestSuite(
            "Suite",
            [new TestGroup("Folder", [Request("A", Bearer("{{a}}")), Request("B", Bearer("{{b}}")), Request("C", Bearer("{{b}}"))], TestScripts.None)],
            [],
            TestScripts.None);

        Assert.Equal("b", BearerTokenRule.BearerVariable(suite));
    }

    private static TestSuite SuiteWithTokenScript(string script)
    {
        var login = Request("Login", TestAuth.None, script);
        var list = Request("List", Bearer("{{token}}"));
        return new TestSuite("Suite", [new TestGroup("Folder", [login, list], TestScripts.None)], [], TestScripts.None);
    }

    private static TestAuth Bearer(string token) =>
        new(TestAuthKind.Bearer, "bearer", new Dictionary<string, string> { ["token"] = token });

    private static TestRequest Request(string name, TestAuth auth, string? testScript = null) =>
        new(name, "GET", "{{baseUrl}}/api", [], null, auth, new TestScripts(null, testScript));
}
