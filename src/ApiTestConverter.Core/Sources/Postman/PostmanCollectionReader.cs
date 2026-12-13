using System.Text.Json;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Sources.Postman;

/// <summary>Reads exported Postman collections in format v2.1 (and v2.0).</summary>
public sealed class PostmanCollectionReader : ITestSuiteReader
{
    /// <inheritdoc />
    public async Task<TestSuite> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        PostmanCollection? collection;
        try
        {
            collection = await JsonSerializer
                .DeserializeAsync<PostmanCollection>(stream, PostmanJson.Options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new CollectionFormatException($"The collection is not valid JSON: {ex.Message}", ex);
        }

        if (collection?.Info is null)
        {
            throw new CollectionFormatException(
                "The file is not a Postman collection in format v2.1: it has no \"info\" section. " +
                "If it is an old v1 collection, open it in Postman and export it again as v2.1.");
        }

        if (!IsSupportedSchema(collection.Info.Schema))
        {
            throw new CollectionFormatException(
                $"Unsupported collection format \"{collection.Info.Schema}\". " +
                "Export the collection from Postman as Collection v2.1.");
        }

        return PostmanMapper.Map(collection);
    }

    /// <summary>Reads a collection from a file.</summary>
    /// <exception cref="CollectionFormatException">The file is not a supported Postman collection.</exception>
    public async Task<TestSuite> ReadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            return await ReadAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsSupportedSchema(string? schema) =>
        schema is not null &&
        (schema.Contains("/collection/v2.1", StringComparison.OrdinalIgnoreCase) ||
         schema.Contains("/collection/v2.0", StringComparison.OrdinalIgnoreCase));
}
