using ApiTestConverter.Core.Ai;
using ApiTestConverter.Core.Reporting;

namespace ApiTestConverter.Core.Generation;

/// <summary>A generated test project, held in memory until it is written to disk.</summary>
/// <param name="Name">Project name, also used as root namespace and default folder name.</param>
/// <param name="Files">Files of the project, with paths relative to the project folder.</param>
/// <param name="ClassCount">Number of generated test classes.</param>
/// <param name="TestCount">Number of generated test methods.</param>
/// <param name="TodoCount">Number of TODO comments for parts that were not converted.</param>
/// <param name="SecretEnvironmentVariables">Environment variables that must be set before the tests run.</param>
/// <param name="Environments">Names of the environments with settings files. The first one is the default.</param>
/// <param name="TokenRequestName">
/// The request the fixture uses to fetch the Bearer token once, or <see langword="null"/> if there is none.
/// </param>
/// <param name="SharedRequestNames">Requests that are sent once, because other tests need values from the response.</param>
/// <param name="Report">What was converted, by what, and what is left. The project has it as a file too.</param>
/// <param name="AiTasks">Scripts that the AI can try to convert, one task per request.</param>
public sealed record GeneratedProject(
    string Name,
    IReadOnlyList<GeneratedFile> Files,
    int ClassCount,
    int TestCount,
    int TodoCount,
    IReadOnlyList<string> SecretEnvironmentVariables,
    IReadOnlyList<string> Environments,
    string? TokenRequestName,
    IReadOnlyList<string> SharedRequestNames,
    ConversionReport Report,
    IReadOnlyList<AiTask> AiTasks)
{
    /// <summary>Postman checks (pm.test and tests["..."]) that the rules converted.</summary>
    public int CheckCount => Report.CountOf(ConvertedBy.Rules);

    /// <summary>Postman checks that the AI converted.</summary>
    public int AiCheckCount => Report.CountOf(ConvertedBy.Ai);

    /// <summary>Postman checks that were left as TODO.</summary>
    public int UnconvertedCheckCount => Report.CountOf(ConvertedBy.Nothing);
}

/// <summary>One generated file.</summary>
/// <param name="Path">Path relative to the project folder, with "/" as separator.</param>
/// <param name="Content">Text of the file.</param>
public sealed record GeneratedFile(string Path, string Content);
