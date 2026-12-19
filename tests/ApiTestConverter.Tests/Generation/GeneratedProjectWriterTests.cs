using ApiTestConverter.Core.Generation;
using ApiTestConverter.Core.Reporting;

namespace ApiTestConverter.Tests.Generation;

public sealed class GeneratedProjectWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "apitest-" + Guid.NewGuid().ToString("N"));

    private static readonly GeneratedProject Project = new(
        "Demo.Tests",
        [new GeneratedFile("Demo.Tests.csproj", "<Project />"), new GeneratedFile("Sub/A.cs", "class A { }")],
        ClassCount: 1,
        TestCount: 0,
        TodoCount: 0,
        SecretEnvironmentVariables: [],
        Environments: [],
        TokenRequestName: null,
        SharedRequestNames: [],
        Report: new ConversionReport("Demo", [], []),
        AiTasks: []);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Writes_all_files_and_creates_folders()
    {
        await GeneratedProjectWriter.WriteAsync(Project, _directory);

        Assert.Equal("<Project />", await File.ReadAllTextAsync(Path.Combine(_directory, "Demo.Tests.csproj")));
        Assert.Equal("class A { }", await File.ReadAllTextAsync(Path.Combine(_directory, "Sub", "A.cs")));
    }

    [Fact]
    public async Task Refuses_a_folder_that_is_not_empty()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "keep.txt"), "mine");

        await Assert.ThrowsAsync<IOException>(() => GeneratedProjectWriter.WriteAsync(Project, _directory));
        Assert.False(File.Exists(Path.Combine(_directory, "Demo.Tests.csproj")));
    }

    [Fact]
    public async Task Overwrite_writes_into_a_folder_that_is_not_empty()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "keep.txt"), "mine");

        await GeneratedProjectWriter.WriteAsync(Project, _directory, overwrite: true);

        Assert.True(File.Exists(Path.Combine(_directory, "Demo.Tests.csproj")));
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(_directory, "keep.txt")));
    }
}
