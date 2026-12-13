using System.Text.Json;
using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Sources.Postman;

/// <summary>Reads exported Postman environment files.</summary>
public sealed class PostmanEnvironmentReader
{
    /// <summary>Reads an environment from a stream.</summary>
    /// <exception cref="CollectionFormatException">The content is not a Postman environment.</exception>
    public async Task<TestEnvironment> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        PostmanEnvironment? environment;
        try
        {
            environment = await JsonSerializer
                .DeserializeAsync<PostmanEnvironment>(stream, PostmanJson.Options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new CollectionFormatException($"The environment is not valid JSON: {ex.Message}", ex);
        }

        if (environment?.Values is null)
        {
            throw new CollectionFormatException(
                "The file is not a Postman environment: it has no \"values\" list.");
        }

        return PostmanMapper.MapEnvironment(environment);
    }

    /// <summary>Reads an environment from a file.</summary>
    /// <exception cref="CollectionFormatException">The file is not a Postman environment.</exception>
    public async Task<TestEnvironment> ReadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            return await ReadAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }
}
