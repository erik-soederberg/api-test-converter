using System.Text.Json;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Sources.Postman;

/// <summary>Turns a Postman collection into the neutral model.</summary>
internal static class PostmanMapper
{
    public static TestSuite Map(PostmanCollection collection)
    {
        var name = string.IsNullOrWhiteSpace(collection.Info?.Name) ? "Collection" : collection.Info.Name;
        var suiteAuth = MapAuth(collection.Auth) ?? TestAuth.None;

        var groups = new List<TestGroup>();
        var rootRequests = new List<TestRequest>();

        foreach (var item in collection.Item ?? [])
        {
            if (IsFolder(item))
            {
                AddFolder(item, parentPath: null, TestScripts.None, suiteAuth, groups);
            }
            else if (item.Request is not null)
            {
                rootRequests.Add(MapRequest(item, suiteAuth));
            }
        }

        // Requests directly in the collection, outside any folder, form a group of their own.
        if (rootRequests.Count > 0)
        {
            groups.Insert(0, new TestGroup(name, rootRequests, TestScripts.None));
        }

        var variables = (collection.Variable ?? [])
            .Where(v => !v.Disabled && !string.IsNullOrEmpty(v.Key))
            .Select(v => new TestVariable(v.Key!, v.Value ?? "", IsSecret(v.Type)))
            .ToList();

        return new TestSuite(name, groups, variables, MapScripts(collection.Event));
    }

    public static TestEnvironment MapEnvironment(PostmanEnvironment environment)
    {
        var name = string.IsNullOrWhiteSpace(environment.Name) ? "Environment" : environment.Name;

        var variables = (environment.Values ?? [])
            .Where(v => v.Enabled && !string.IsNullOrEmpty(v.Key))
            .Select(v => new TestVariable(v.Key!, v.Value ?? "", IsSecret(v.Type)))
            .ToList();

        return new TestEnvironment(name, variables);
    }

    private static bool IsFolder(PostmanItem item) => item.Item is not null && item.Request is null;

    private static bool IsSecret(string? type) => string.Equals(type, "secret", StringComparison.OrdinalIgnoreCase);

    private static void AddFolder(
        PostmanItem folder,
        string? parentPath,
        TestScripts parentScripts,
        TestAuth inheritedAuth,
        List<TestGroup> groups)
    {
        var folderName = string.IsNullOrWhiteSpace(folder.Name) ? "Folder" : folder.Name;
        var path = parentPath is null ? folderName : $"{parentPath}/{folderName}";
        var scripts = Combine(parentScripts, MapScripts(folder.Event));
        var auth = MapAuth(folder.Auth) ?? inheritedAuth;

        var requests = new List<TestRequest>();
        var subfolders = new List<PostmanItem>();

        foreach (var item in folder.Item ?? [])
        {
            if (IsFolder(item))
            {
                subfolders.Add(item);
            }
            else if (item.Request is not null)
            {
                requests.Add(MapRequest(item, auth));
            }
        }

        if (requests.Count > 0)
        {
            groups.Add(new TestGroup(path, requests, scripts));
        }

        foreach (var subfolder in subfolders)
        {
            AddFolder(subfolder, path, scripts, auth, groups);
        }
    }

    private static TestRequest MapRequest(PostmanItem item, TestAuth inheritedAuth)
    {
        var request = item.Request!;

        var headers = (request.Header ?? [])
            .Where(h => !h.Disabled && !string.IsNullOrEmpty(h.Key))
            .Select(h => new TestHeader(h.Key!, h.Value ?? ""))
            .ToList();

        return new TestRequest(
            Name: string.IsNullOrWhiteSpace(item.Name) ? "Request" : item.Name,
            Method: string.IsNullOrWhiteSpace(request.Method) ? "GET" : request.Method.ToUpperInvariant(),
            Url: request.Url ?? "",
            Headers: headers,
            Body: MapBody(request.Body),
            Auth: MapAuth(request.Auth) ?? inheritedAuth,
            Scripts: MapScripts(item.Event));
    }

    private static TestBody? MapBody(PostmanBody? body)
    {
        if (body is null || body.Disabled)
        {
            return null;
        }

        switch (body.Mode)
        {
            case "raw":
                return string.IsNullOrEmpty(body.Raw)
                    ? null
                    : new TestBody(TestBodyKind.Raw, body.Raw, body.Options?.Raw?.Language, []);

            case "urlencoded":
                var urlEncoded = EnabledFields(body.Urlencoded);
                return urlEncoded.Count == 0 ? null : new TestBody(TestBodyKind.UrlEncoded, null, null, urlEncoded);

            case "formdata":
                var formFields = body.Formdata ?? [];
                if (formFields.Any(f => !f.Disabled && string.Equals(f.Type, "file", StringComparison.OrdinalIgnoreCase)))
                {
                    return new TestBody(TestBodyKind.Unsupported, null, null, []);
                }

                var formData = EnabledFields(formFields);
                return formData.Count == 0 ? null : new TestBody(TestBodyKind.FormData, null, null, formData);

            case "graphql":
                return body.Graphql?.Query is null
                    ? null
                    : new TestBody(TestBodyKind.GraphQl, GraphQlPayload(body.Graphql), "json", []);

            case null or "":
                return null;

            default:
                // "file" and modes added to Postman later.
                return new TestBody(TestBodyKind.Unsupported, null, null, []);
        }
    }

    private static List<TestHeader> EnabledFields(List<PostmanKeyValue>? fields) =>
        (fields ?? [])
            .Where(f => !f.Disabled && !string.IsNullOrEmpty(f.Key))
            .Select(f => new TestHeader(f.Key!, f.Value ?? ""))
            .ToList();

    /// <summary>The JSON that Postman sends for a GraphQL body: query and variables.</summary>
    private static string GraphQlPayload(PostmanGraphQl graphQl)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("query", graphQl.Query);

            if (!string.IsNullOrWhiteSpace(graphQl.Variables))
            {
                writer.WritePropertyName("variables");
                try
                {
                    using var variables = JsonDocument.Parse(graphQl.Variables);
                    variables.RootElement.WriteTo(writer);
                }
                catch (JsonException)
                {
                    // Variables that are not valid JSON (for example with {{placeholders}}) are kept as text.
                    writer.WriteStringValue(graphQl.Variables);
                }
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Returns <see langword="null"/> when the auth is inherited from the parent.</summary>
    private static TestAuth? MapAuth(PostmanAuth? auth)
    {
        if (auth?.Type is null || auth.Type == "inherit")
        {
            return null;
        }

        if (auth.Type == "noauth")
        {
            return TestAuth.None;
        }

        var kind = auth.Type switch
        {
            "basic" => TestAuthKind.Basic,
            "bearer" => TestAuthKind.Bearer,
            "apikey" => TestAuthKind.ApiKey,
            "oauth2" => TestAuthKind.OAuth2,
            _ => TestAuthKind.Unsupported,
        };

        var parameters = new Dictionary<string, string>();

        if (auth.Settings is not null && auth.Settings.TryGetValue(auth.Type, out var settings))
        {
            if (settings.ValueKind == JsonValueKind.Array)
            {
                // v2.1: [ { "key": "username", "value": "..." } ]
                foreach (var entry in settings.EnumerateArray())
                {
                    if (entry.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String)
                    {
                        parameters[key.GetString()!] = entry.TryGetProperty("value", out var value)
                            ? PostmanJson.ToText(value)
                            : "";
                    }
                }
            }
            else if (settings.ValueKind == JsonValueKind.Object)
            {
                // v2.0: { "username": "...", "password": "..." }
                foreach (var property in settings.EnumerateObject())
                {
                    parameters[property.Name] = PostmanJson.ToText(property.Value);
                }
            }
        }

        return new TestAuth(kind, auth.Type, parameters);
    }

    private static TestScripts MapScripts(List<PostmanEvent>? events)
    {
        if (events is null || events.Count == 0)
        {
            return TestScripts.None;
        }

        return new TestScripts(ScriptFor(events, "prerequest"), ScriptFor(events, "test"));
    }

    private static string? ScriptFor(List<PostmanEvent> events, string listen)
    {
        var parts = events
            .Where(e => !e.Disabled && e.Listen == listen && !string.IsNullOrWhiteSpace(e.Script?.Exec))
            .Select(e => e.Script!.Exec!)
            .ToList();

        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    private static TestScripts Combine(TestScripts outer, TestScripts inner) =>
        new(Join(outer.PreRequest, inner.PreRequest), Join(outer.Test, inner.Test));

    private static string? Join(string? first, string? second) =>
        first is null ? second : second is null ? first : $"{first}\n{second}";
}
