namespace ApiTestConverter.Core.Ai;

/// <summary>Script code of one request that the rules could not convert, for the AI to convert.</summary>
/// <param name="RequestName">Name of the request in Postman.</param>
/// <param name="ClassName">The generated test class.</param>
/// <param name="MethodName">The generated test method.</param>
/// <param name="TestCode">The generated test method, with the original scripts as TODO comments.</param>
/// <param name="PreRequestScript">What is left of the pre-request scripts, or <see langword="null"/>.</param>
/// <param name="TestScript">What is left of the test scripts, or <see langword="null"/>.</param>
/// <param name="CheckNames">Names of the Postman checks in the test script. The answer must account for all of them.</param>
/// <param name="FirstLine">First line of the test in the class file, to connect build errors to the task.</param>
/// <param name="LastLine">Last line of the test in the class file.</param>
/// <param name="Shared">Where the request is sent, if ApiClientFixture sends it, or <see langword="null"/> if the test does.</param>
/// <param name="Schemas">
/// Values of variables that the scripts read as a JSON schema, by name. Other values are never sent to the AI.
/// </param>
/// <param name="RunsInEveryTest">Whether the script belongs to the collection, so its checks are a part of every test.</param>
public sealed record AiTask(
    string RequestName,
    string ClassName,
    string MethodName,
    string TestCode,
    string? PreRequestScript,
    string? TestScript,
    IReadOnlyList<string> CheckNames,
    int FirstLine,
    int LastLine,
    SharedRequestCode? Shared = null,
    bool RunsInEveryTest = false,
    IReadOnlyDictionary<string, string>? Schemas = null)
{
    /// <summary>Identifies the task, also when the project is generated again with answers.</summary>
    public string Id => $"{ClassName}.{MethodName}";
}

/// <summary>The generated method that sends a shared request. A converted pre-request script is placed in it.</summary>
/// <param name="Code">The method, with the original pre-request script as a TODO comment.</param>
/// <param name="FirstLine">First line of the method in <see cref="FileName"/>.</param>
public sealed record SharedRequestCode(string Code, int FirstLine)
{
    /// <summary>The file with all shared requests, without its folder, as in the compiler's error messages.</summary>
    public const string FileName = "ApiClientFixture.SharedRequests.cs";
}
