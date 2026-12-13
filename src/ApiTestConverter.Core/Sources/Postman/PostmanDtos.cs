using System.Text.Json;
using System.Text.Json.Serialization;

namespace ApiTestConverter.Core.Sources.Postman;

// Postman Collection Format v2.1 (and v2.0), only the parts the tool uses.
// Schema: https://schema.postman.com/collection/json/v2.1.0/draft-07/collection.json

internal sealed class PostmanCollection
{
    public PostmanInfo? Info { get; init; }
    public List<PostmanItem>? Item { get; init; }
    public PostmanAuth? Auth { get; init; }
    public List<PostmanEvent>? Event { get; init; }
    public List<PostmanVariable>? Variable { get; init; }
}

internal sealed class PostmanInfo
{
    public string? Name { get; init; }
    public string? Schema { get; init; }
}

/// <summary>A folder (has <see cref="Item"/>) or a request (has <see cref="Request"/>).</summary>
internal sealed class PostmanItem
{
    public string? Name { get; init; }
    public List<PostmanItem>? Item { get; init; }

    [JsonConverter(typeof(PostmanRequestConverter))]
    public PostmanRequest? Request { get; init; }

    public PostmanAuth? Auth { get; init; }
    public List<PostmanEvent>? Event { get; init; }
}

internal sealed class PostmanRequest
{
    public string? Method { get; init; }

    [JsonConverter(typeof(PostmanUrlConverter))]
    public string? Url { get; init; }

    public List<PostmanKeyValue>? Header { get; init; }
    public PostmanBody? Body { get; init; }
    public PostmanAuth? Auth { get; init; }
}

internal sealed class PostmanKeyValue
{
    public string? Key { get; init; }

    [JsonConverter(typeof(LenientStringConverter))]
    public string? Value { get; init; }

    public string? Type { get; init; }
    public bool Disabled { get; init; }
}

internal sealed class PostmanBody
{
    public string? Mode { get; init; }
    public string? Raw { get; init; }
    public List<PostmanKeyValue>? Urlencoded { get; init; }
    public List<PostmanKeyValue>? Formdata { get; init; }
    public PostmanGraphQl? Graphql { get; init; }
    public PostmanBodyOptions? Options { get; init; }
    public bool Disabled { get; init; }
}

internal sealed class PostmanGraphQl
{
    public string? Query { get; init; }

    [JsonConverter(typeof(LenientStringConverter))]
    public string? Variables { get; init; }
}

internal sealed class PostmanBodyOptions
{
    public PostmanRawOptions? Raw { get; init; }
}

internal sealed class PostmanRawOptions
{
    public string? Language { get; init; }
}

/// <summary>
/// Auth has a type and a property with the same name holding its settings,
/// for example <c>{ "type": "basic", "basic": [ ... ] }</c>.
/// </summary>
internal sealed class PostmanAuth
{
    public string? Type { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Settings { get; set; }
}

internal sealed class PostmanEvent
{
    public string? Listen { get; init; }
    public PostmanScript? Script { get; init; }
    public bool Disabled { get; init; }
}

internal sealed class PostmanScript
{
    [JsonConverter(typeof(PostmanExecConverter))]
    public string? Exec { get; init; }
}

internal sealed class PostmanVariable
{
    public string? Key { get; init; }

    [JsonConverter(typeof(LenientStringConverter))]
    public string? Value { get; init; }

    public string? Type { get; init; }
    public bool Disabled { get; init; }
}

internal sealed class PostmanEnvironment
{
    public string? Name { get; init; }
    public List<PostmanEnvironmentValue>? Values { get; init; }
}

internal sealed class PostmanEnvironmentValue
{
    public string? Key { get; init; }

    [JsonConverter(typeof(LenientStringConverter))]
    public string? Value { get; init; }

    public string? Type { get; init; }
    public bool Enabled { get; init; } = true;
}
