namespace ApiTestConverter.Core.Ai;

/// <summary>Builds and runs a generated project. The dotnet command in real use, a fake in the tests.</summary>
public interface IProjectRunner
{
    /// <summary>Builds the project in <paramref name="directory"/>.</summary>
    Task<BuildResult> BuildAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>Runs the tests of a project that is already built.</summary>
    /// <param name="directory">Folder of the project.</param>
    /// <param name="tests">Tests to run, as "Class.Method", or <see langword="null"/> for all.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    Task<IReadOnlyList<TestOutcome>> TestAsync(string directory, IReadOnlyList<string>? tests, CancellationToken cancellationToken = default);
}

/// <summary>Result of a build.</summary>
public sealed record BuildResult(bool Success, IReadOnlyList<BuildError> Errors);

/// <summary>A compiler error.</summary>
/// <param name="File">File name without folder.</param>
/// <param name="Line">Line number, from 1.</param>
/// <param name="Message">For example "CS0103: The name 'x' does not exist in the current context".</param>
public sealed record BuildError(string File, int Line, string Message);

/// <summary>Result of one test.</summary>
/// <param name="Name">Full name, for example "Demo.Tests.TicketsTests.Get_ticket".</param>
/// <param name="Passed">Whether it passed.</param>
/// <param name="Message">The failure message, or an empty string.</param>
public sealed record TestOutcome(string Name, bool Passed, string Message);
