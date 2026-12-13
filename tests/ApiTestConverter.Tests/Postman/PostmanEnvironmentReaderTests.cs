using System.Text;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Sources;
using ApiTestConverter.Core.Sources.Postman;

namespace ApiTestConverter.Tests.Postman;

public class PostmanEnvironmentReaderTests
{
    private static readonly string LocalEnvironment =
        Path.Combine(AppContext.BaseDirectory, "TestData", "environments", "local.postman_environment.json");

    private readonly PostmanEnvironmentReader _reader = new();

    [Fact]
    public async Task Demo_environment_is_read_with_secrets_marked()
    {
        var environment = await _reader.ReadFileAsync(LocalEnvironment);

        Assert.Equal("Demo - Local", environment.Name);
        Assert.Equal(new[] { "baseUrl", "apiUser", "apiPassword", "apiKey" }, environment.Variables.Select(v => v.Key));
        Assert.Equal("http://localhost:5080", environment.Variables[0].Value);
        Assert.Equal(new[] { false, false, true, true }, environment.Variables.Select(v => v.IsSecret));
    }

    [Fact]
    public async Task Disabled_values_are_skipped_and_numbers_read_as_text()
    {
        var environment = await ReadJsonAsync("""
            {
              "name": "Mixed",
              "values": [
                { "key": "timeout", "value": 30, "enabled": true },
                { "key": "old", "value": "x", "enabled": false }
              ]
            }
            """);

        var variable = Assert.Single(environment.Variables);
        Assert.Equal("timeout", variable.Key);
        Assert.Equal("30", variable.Value);
    }

    [Fact]
    public async Task A_collection_is_not_accepted_as_an_environment()
    {
        await Assert.ThrowsAsync<CollectionFormatException>(() => ReadJsonAsync("""
            { "info": { "name": "A collection" }, "item": [] }
            """));
    }

    private Task<TestEnvironment> ReadJsonAsync(string json) =>
        _reader.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)));
}
