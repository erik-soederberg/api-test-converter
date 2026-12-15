namespace ApiTestConverter.Core.Generation;

/// <summary>A generated test project, held in memory until it is written to disk.</summary>
/// <param name="Name">Project name, also used as root namespace and default folder name.</param>
/// <param name="Files">Files of the project, with paths relative to the project folder.</param>
/// <param name="ClassCount">Number of generated test classes.</param>
/// <param name="TestCount">Number of generated test methods.</param>
/// <param name="TodoCount">Number of TODO comments for parts that were not converted.</param>
/// <param name="SecretEnvironmentVariables">Environment variables that must be set before the tests run.</param>
public sealed record GeneratedProject(
    string Name,
    IReadOnlyList<GeneratedFile> Files,
    int ClassCount,
    int TestCount,
    int TodoCount,
    IReadOnlyList<string> SecretEnvironmentVariables);

/// <summary>One generated file.</summary>
/// <param name="Path">Path relative to the project folder, with "/" as separator.</param>
/// <param name="Content">Text of the file.</param>
public sealed record GeneratedFile(string Path, string Content);
