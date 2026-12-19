using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Tests.Ai;

public class SecretMaskTests
{
    [Fact]
    public void Secret_variable_is_replaced_with_its_name()
    {
        var environment = new TestEnvironment("Local", [new("apiKey", "demo-api-key", true), new("baseUrl", "http://localhost", false)]);

        var text = SecretMask.For(Suite(), [environment]).Apply("send(\"http://localhost\", \"demo-api-key\")");

        Assert.Equal("send(\"http://localhost\", \"{{apiKey}}\")", text);
    }

    [Fact]
    public void Credential_written_directly_in_the_auth_settings_is_removed()
    {
        var auth = new TestAuth(TestAuthKind.Basic, "basic", new Dictionary<string, string> { ["username"] = "anna", ["password"] = "summer-rain" });

        Assert.Equal("log('<secret>')", SecretMask.For(Suite(auth), []).Apply("log('summer-rain')"));
    }

    [Theory]
    [InlineData("\"Authorization\": \"Bearer abc123def\"", "\"Authorization\": \"Bearer <secret>\"")]
    [InlineData("'Authorization': 'Basic ZGVtbzpkZW1v'", "'Authorization': 'Basic <secret>'")]
    [InlineData("password: \"hunter\"", "password: \"<secret>\"")]
    [InlineData("\"X-Api-Key\": 'k1'", "\"X-Api-Key\": '<secret>'")]
    [InlineData("const authToken = `t1`;", "const authToken = `<secret>`;")]
    [InlineData("pm.environment.set(\"token\", \"t1\");", "pm.environment.set(\"token\", \"<secret>\");")]
    [InlineData("Resolve(\"{\\\"password\\\": \\\"hunter\\\"}\")", "Resolve(\"{\\\"password\\\": \\\"<secret>\\\"}\")")]
    [InlineData("TryAddWithoutValidation(\"X-Api-Key\", Resolve(\"k1\"))", "TryAddWithoutValidation(\"X-Api-Key\", Resolve(\"<secret>\"))")]
    [InlineData("https://anna:hunter@example.com/", "https://anna:<secret>@example.com/")]
    [InlineData("x = \"eyJhbGciOi.eyJzdWIiOi.c2ln\"", "x = \"<secret>\"")]
    public void Text_that_looks_like_a_credential_is_removed(string text, string expected)
    {
        Assert.Equal(expected, SecretMask.For(Suite(), []).Apply(text));
    }

    [Theory]
    [InlineData("\"Authorization\": \"Bearer \" + pm.collectionVariables.get(\"token\")")]
    [InlineData("ApiAuth.Bearer(\"{{token}}\")")]
    [InlineData("password: \"{{password}}\"")]
    [InlineData("pm.expect(json.token_type).to.eql(\"Bearer\");")]
    [InlineData("pm.test(\"Basic information is returned\", function () {")]
    [InlineData("raw: JSON.stringify({ title: \"Setup ticket\", assigneeId: 3 })")]
    public void Other_text_is_kept(string text)
    {
        Assert.Equal(text, SecretMask.For(Suite(), []).Apply(text));
    }

    private static TestSuite Suite(TestAuth? auth = null) =>
        new("Suite", [new TestGroup("Folder", [new TestRequest("A", "GET", "/", [], null, auth ?? TestAuth.None, TestScripts.None)], TestScripts.None)], [], TestScripts.None);
}
