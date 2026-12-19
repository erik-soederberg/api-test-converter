namespace ApiTestConverter.Core.Ai;

/// <summary>Script code of one request that the rules could not convert, for the AI to convert.</summary>
/// <param name="RequestName">Name of the request in Postman.</param>
/// <param name="ClassName">The generated test class.</param>
/// <param name="MethodName">The generated test method.</param>
/// <param name="TestCode">The generated test method, with the original scripts as TODO comments.</param>
/// <param name="PreRequestScript">What is left of the pre-request scripts, or <see langword="null"/>.</param>
/// <param name="TestScript">What is left of the test scripts, or <see langword="null"/>.</param>
/// <param name="CheckNames">Names of the Postman checks in the test script. The answer must account for all of them.</param>
public sealed record AiTask(
    string RequestName,
    string ClassName,
    string MethodName,
    string TestCode,
    string? PreRequestScript,
    string? TestScript,
    IReadOnlyList<string> CheckNames);
