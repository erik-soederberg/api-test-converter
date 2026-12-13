using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ApiTestConverter.Core.Sources.Postman;

internal static class PostmanJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Text of a JSON value: strings as they are, other values as JSON.</summary>
    public static string ToText(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => element.GetRawText(),
    };
}

/// <summary>Reads a value that is usually a string but may be a number, boolean or object.</summary>
internal sealed class LenientStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        using var document = JsonDocument.ParseValue(ref reader);
        return PostmanJson.ToText(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

/// <summary>Reads a script, which Postman stores as an array of lines or as one string.</summary>
internal sealed class PostmanExecConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("A script must be a string or an array of strings.");
        }

        return string.Join("\n", root.EnumerateArray().Select(PostmanJson.ToText));
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

/// <summary>
/// Reads a URL, which Postman stores as a string or as an object with "raw" and its parts.
/// Returns the URL as text with variables such as {{baseUrl}} kept.
/// </summary>
internal sealed class PostmanUrlConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        using var document = JsonDocument.ParseValue(ref reader);
        var url = document.RootElement;
        if (url.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("A URL must be a string or an object.");
        }

        if (url.TryGetProperty("raw", out var raw) && raw.ValueKind == JsonValueKind.String)
        {
            return raw.GetString();
        }

        return Compose(url);
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);

    private static string Compose(JsonElement url)
    {
        var text = new StringBuilder();

        if (url.TryGetProperty("protocol", out var protocol))
        {
            text.Append(PostmanJson.ToText(protocol)).Append("://");
        }

        if (url.TryGetProperty("host", out var host))
        {
            text.Append(JoinParts(host, "."));
        }

        if (url.TryGetProperty("port", out var port))
        {
            text.Append(':').Append(PostmanJson.ToText(port));
        }

        if (url.TryGetProperty("path", out var path))
        {
            var joined = JoinParts(path, "/");
            if (joined.Length > 0)
            {
                text.Append('/').Append(joined.TrimStart('/'));
            }
        }

        if (url.TryGetProperty("query", out var query) && query.ValueKind == JsonValueKind.Array)
        {
            var pairs = query.EnumerateArray()
                .Where(q => !(q.TryGetProperty("disabled", out var d) && d.ValueKind == JsonValueKind.True))
                .Select(q => string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}={1}",
                    q.TryGetProperty("key", out var k) ? PostmanJson.ToText(k) : "",
                    q.TryGetProperty("value", out var v) ? PostmanJson.ToText(v) : ""))
                .ToList();

            if (pairs.Count > 0)
            {
                text.Append('?').Append(string.Join("&", pairs));
            }
        }

        return text.ToString();
    }

    private static string JoinParts(JsonElement parts, string separator)
    {
        if (parts.ValueKind != JsonValueKind.Array)
        {
            return PostmanJson.ToText(parts);
        }

        return string.Join(separator, parts.EnumerateArray().Select(part =>
            part.ValueKind == JsonValueKind.Object && part.TryGetProperty("value", out var value)
                ? PostmanJson.ToText(value)
                : PostmanJson.ToText(part)));
    }
}

/// <summary>Reads a request, which Postman may store as just a URL string.</summary>
internal sealed class PostmanRequestConverter : JsonConverter<PostmanRequest>
{
    public override PostmanRequest? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new PostmanRequest { Method = "GET", Url = reader.GetString() };
        }

        return JsonSerializer.Deserialize<PostmanRequest>(ref reader, options);
    }

    public override void Write(Utf8JsonWriter writer, PostmanRequest value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}
