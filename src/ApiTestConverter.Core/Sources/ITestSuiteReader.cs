using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Sources;

/// <summary>Reads a test suite from a source format, such as a Postman collection.</summary>
public interface ITestSuiteReader
{
    /// <summary>Reads a test suite from a stream.</summary>
    /// <exception cref="CollectionFormatException">The content is not in a supported format.</exception>
    Task<TestSuite> ReadAsync(Stream stream, CancellationToken cancellationToken = default);
}

/// <summary>Thrown when a collection or environment file cannot be read.</summary>
public sealed class CollectionFormatException : Exception
{
    /// <summary>Creates the exception with a message.</summary>
    public CollectionFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and the error that caused it.</summary>
    public CollectionFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
