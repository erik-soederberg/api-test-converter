using System.Text;
using ApiTestConverter.Core.Model;
using ApiTestConverter.Core.Sources;
using ApiTestConverter.Core.Sources.Postman;

namespace ApiTestConverter.Tests.Postman;

public class PostmanCollectionReaderTests
{
    private static readonly string DemoCollection =
        Path.Combine(AppContext.BaseDirectory, "TestData", "tickets.postman_collection.json");

    private readonly PostmanCollectionReader _reader = new();

    // ----- The demo collection -----

    [Fact]
    public async Task Demo_collection_has_one_group_per_folder()
    {
        var suite = await _reader.ReadFileAsync(DemoCollection);

        Assert.Equal("ApiTestConverter Demo - Tickets", suite.Name);
        Assert.Equal(new[] { "Auth", "Health", "Tickets", "Comments", "Users" }, suite.Groups.Select(g => g.Name));
        Assert.Equal(12, suite.Groups.Sum(g => g.Requests.Count));
    }

    [Fact]
    public async Task Demo_collection_variables_are_read()
    {
        var suite = await _reader.ReadFileAsync(DemoCollection);

        Assert.Equal(new[] { "token", "createdTicketId", "setupTicketId" }, suite.Variables.Select(v => v.Key));
    }

    [Fact]
    public async Task Request_without_auth_inherits_bearer_from_collection()
    {
        var request = await DemoRequestAsync("List open tickets");

        Assert.Equal(TestAuthKind.Bearer, request.Auth.Kind);
        Assert.Equal("{{token}}", request.Auth.Get("token"));
        Assert.Equal("{{baseUrl}}/api/tickets?status=Open", request.Url);
    }

    [Fact]
    public async Task Request_auth_overrides_collection_auth()
    {
        var request = await DemoRequestAsync("Get token");

        Assert.Equal(TestAuthKind.Basic, request.Auth.Kind);
        Assert.Equal("{{apiUser}}", request.Auth.Get("username"));
        Assert.Equal("{{apiPassword}}", request.Auth.Get("password"));
    }

    [Fact]
    public async Task Noauth_on_request_means_no_auth()
    {
        var request = await DemoRequestAsync("Health check");

        Assert.Equal(TestAuthKind.None, request.Auth.Kind);
        Assert.Equal("http://localhost:5080/api/health", request.Url);
    }

    [Fact]
    public async Task Folder_auth_applies_to_its_requests()
    {
        var suite = await _reader.ReadFileAsync(DemoCollection);
        var users = Assert.Single(suite.Groups, g => g.Name == "Users");

        foreach (var request in users.Requests)
        {
            Assert.Equal(TestAuthKind.ApiKey, request.Auth.Kind);
            Assert.Equal("X-Api-Key", request.Auth.Get("key"));
            Assert.Equal("{{apiKey}}", request.Auth.Get("value"));
            Assert.Equal("header", request.Auth.Get("in"));
        }
    }

    [Fact]
    public async Task Scripts_are_read_with_lines_joined()
    {
        var request = await DemoRequestAsync("Create ticket");

        Assert.Equal("pm.variables.set(\"ticketTitle\", \"Demo ticket \" + Date.now());", request.Scripts.PreRequest);
        Assert.NotNull(request.Scripts.Test);
        Assert.StartsWith("pm.test(\"Status code is 201\", function () {\n", request.Scripts.Test);
        Assert.Contains("pm.collectionVariables.set(\"createdTicketId\", json.id);", request.Scripts.Test);
    }

    [Fact]
    public async Task Raw_json_body_and_headers_are_read()
    {
        var request = await DemoRequestAsync("Create ticket");

        Assert.Equal("POST", request.Method);
        Assert.NotNull(request.Body);
        Assert.Equal(TestBodyKind.Raw, request.Body.Kind);
        Assert.Equal("json", request.Body.Language);
        Assert.Contains("\"title\": \"{{ticketTitle}}\"", request.Body.Content);
        Assert.Contains(new TestHeader("Content-Type", "application/json"), request.Headers);
    }

    [Fact]
    public async Task Request_without_body_has_null_body()
    {
        var request = await DemoRequestAsync("Get ticket by id");

        Assert.Null(request.Body);
        Assert.Null(request.Scripts.PreRequest);
    }

    // ----- Format variations -----

    [Fact]
    public async Task Request_and_url_given_as_strings_are_read()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Strings", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "item": [
                { "name": "Plain", "request": "https://example.com/plain" },
                { "name": "String url", "request": { "method": "delete", "url": "https://example.com/items/1" } }
              ]
            }
            """);

        var group = Assert.Single(suite.Groups);
        Assert.Equal("Strings", group.Name);
        Assert.Equal("GET", group.Requests[0].Method);
        Assert.Equal("https://example.com/plain", group.Requests[0].Url);
        Assert.Equal("DELETE", group.Requests[1].Method);
        Assert.Equal("https://example.com/items/1", group.Requests[1].Url);
    }

    [Fact]
    public async Task Url_object_without_raw_is_composed_from_parts()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Parts", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "item": [
                {
                  "name": "Composed",
                  "request": {
                    "method": "GET",
                    "url": {
                      "protocol": "https",
                      "host": [ "api", "example", "com" ],
                      "port": "8443",
                      "path": [ "v1", { "value": "items" } ],
                      "query": [
                        { "key": "page", "value": "2" },
                        { "key": "debug", "value": "true", "disabled": true }
                      ]
                    }
                  }
                }
              ]
            }
            """);

        var request = Assert.Single(Assert.Single(suite.Groups).Requests);
        Assert.Equal("https://api.example.com:8443/v1/items?page=2", request.Url);
    }

    [Fact]
    public async Task Nested_folders_get_a_path_and_inherit_scripts_and_auth()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Nested", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "event": [ { "listen": "prerequest", "script": { "exec": "console.log('collection');" } } ],
              "item": [
                {
                  "name": "Outer",
                  "auth": { "type": "bearer", "bearer": [ { "key": "token", "value": "outer-token" } ] },
                  "event": [ { "listen": "test", "script": { "exec": [ "// outer test" ] } } ],
                  "item": [
                    {
                      "name": "Inner",
                      "event": [ { "listen": "test", "script": { "exec": [ "// inner test" ] } } ],
                      "item": [ { "name": "Deep request", "request": { "method": "GET", "url": "https://example.com" } } ]
                    }
                  ]
                }
              ]
            }
            """);

        Assert.Equal("console.log('collection');", suite.Scripts.PreRequest);

        var group = Assert.Single(suite.Groups);
        Assert.Equal("Outer/Inner", group.Name);
        Assert.Equal("// outer test\n// inner test", group.Scripts.Test);

        var request = Assert.Single(group.Requests);
        Assert.Equal(TestAuthKind.Bearer, request.Auth.Kind);
        Assert.Equal("outer-token", request.Auth.Get("token"));
    }

    [Fact]
    public async Task Requests_outside_folders_come_first_in_a_group_named_after_the_collection()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Mixed", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "item": [
                { "name": "Folder", "item": [ { "name": "In folder", "request": "https://example.com/a" } ] },
                { "name": "At root", "request": "https://example.com/b" }
              ]
            }
            """);

        Assert.Equal(new[] { "Mixed", "Folder" }, suite.Groups.Select(g => g.Name));
        Assert.Equal("At root", Assert.Single(suite.Groups[0].Requests).Name);
    }

    [Fact]
    public async Task Disabled_headers_and_scripts_are_skipped()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Disabled", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "item": [
                {
                  "name": "Request",
                  "event": [
                    { "listen": "test", "disabled": true, "script": { "exec": "// off" } },
                    { "listen": "test", "script": { "exec": "// on" } }
                  ],
                  "request": {
                    "method": "GET",
                    "url": "https://example.com",
                    "header": [
                      { "key": "X-On", "value": "1" },
                      { "key": "X-Off", "value": "2", "disabled": true }
                    ]
                  }
                }
              ]
            }
            """);

        var request = Assert.Single(Assert.Single(suite.Groups).Requests);
        Assert.Equal("// on", request.Scripts.Test);
        Assert.Equal(new TestHeader("X-On", "1"), Assert.Single(request.Headers));
    }

    [Fact]
    public async Task Auth_in_v2_0_object_form_is_read()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Old auth", "schema": "https://schema.getpostman.com/json/collection/v2.0.0/collection.json" },
              "auth": { "type": "basic", "basic": { "username": "anna", "password": "secret" } },
              "item": [ { "name": "Request", "request": "https://example.com" } ]
            }
            """);

        var request = Assert.Single(Assert.Single(suite.Groups).Requests);
        Assert.Equal(TestAuthKind.Basic, request.Auth.Kind);
        Assert.Equal("anna", request.Auth.Get("username"));
    }

    [Fact]
    public async Task Unknown_auth_type_is_kept_as_unsupported()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Digest", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "auth": { "type": "digest", "digest": [ { "key": "username", "value": "anna" } ] },
              "item": [ { "name": "Request", "request": "https://example.com" } ]
            }
            """);

        var auth = Assert.Single(Assert.Single(suite.Groups).Requests).Auth;
        Assert.Equal(TestAuthKind.Unsupported, auth.Kind);
        Assert.Equal("digest", auth.SourceType);
    }

    [Fact]
    public async Task GraphQl_body_becomes_the_json_that_Postman_sends()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "GraphQL", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "item": [
                {
                  "name": "Query",
                  "request": {
                    "method": "POST",
                    "url": "https://example.com/graphql",
                    "body": { "mode": "graphql", "graphql": { "query": "{ user(id: 1) { name } }", "variables": "{\"id\": 1}" } }
                  }
                }
              ]
            }
            """);

        var body = Assert.Single(Assert.Single(suite.Groups).Requests).Body;
        Assert.NotNull(body);
        Assert.Equal(TestBodyKind.GraphQl, body.Kind);
        Assert.Equal("{\"query\":\"{ user(id: 1) { name } }\",\"variables\":{\"id\":1}}", body.Content);
    }

    [Fact]
    public async Task Form_data_with_a_file_is_unsupported()
    {
        var suite = await ReadJsonAsync("""
            {
              "info": { "name": "Upload", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
              "item": [
                {
                  "name": "Upload",
                  "request": {
                    "method": "POST",
                    "url": "https://example.com/upload",
                    "body": { "mode": "formdata", "formdata": [ { "key": "file", "type": "file", "src": "a.pdf" } ] }
                  }
                }
              ]
            }
            """);

        var body = Assert.Single(Assert.Single(suite.Groups).Requests).Body;
        Assert.NotNull(body);
        Assert.Equal(TestBodyKind.Unsupported, body.Kind);
    }

    // ----- Errors -----

    [Fact]
    public async Task Old_v1_collection_is_rejected_with_a_clear_message()
    {
        var error = await Assert.ThrowsAsync<CollectionFormatException>(() => ReadJsonAsync("""
            { "id": "1", "name": "Old", "requests": [] }
            """));

        Assert.Contains("v2.1", error.Message);
    }

    [Fact]
    public async Task Unknown_schema_is_rejected()
    {
        var error = await Assert.ThrowsAsync<CollectionFormatException>(() => ReadJsonAsync("""
            { "info": { "name": "Future", "schema": "https://schema.getpostman.com/json/collection/v3.0.0/collection.json" } }
            """));

        Assert.Contains("v3.0.0", error.Message);
    }

    [Fact]
    public async Task Invalid_json_is_rejected()
    {
        await Assert.ThrowsAsync<CollectionFormatException>(() => ReadJsonAsync("{ not json"));
    }

    // ----- Helpers -----

    private async Task<TestRequest> DemoRequestAsync(string name)
    {
        var suite = await _reader.ReadFileAsync(DemoCollection);
        return suite.Groups.SelectMany(g => g.Requests).Single(r => r.Name == name);
    }

    private Task<TestSuite> ReadJsonAsync(string json) =>
        _reader.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)));
}
