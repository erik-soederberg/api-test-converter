using System.Text;

namespace ApiTestConverter.Core.Generation;

/// <summary>Writes a generated project to a folder.</summary>
public static class GeneratedProjectWriter
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Writes all files of the project to <paramref name="directory"/>.</summary>
    /// <param name="project">The project to write.</param>
    /// <param name="directory">Target folder. It is created if it does not exist.</param>
    /// <param name="overwrite">
    /// Whether to write into a folder that already has files. Files with the same names are replaced;
    /// other files are left as they are.
    /// </param>
    /// <exception cref="IOException">The folder is not empty and <paramref name="overwrite"/> is false.</exception>
    public static async Task WriteAsync(
        GeneratedProject project,
        string directory,
        bool overwrite = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!overwrite && Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new IOException($"The output folder \"{directory}\" is not empty.");
        }

        Directory.CreateDirectory(directory);

        foreach (var file in project.Files)
        {
            var path = Path.Combine(directory, file.Path.Replace('/', Path.DirectorySeparatorChar));
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            await File.WriteAllTextAsync(path, file.Content, Utf8WithoutBom, cancellationToken).ConfigureAwait(false);
        }
    }
}
