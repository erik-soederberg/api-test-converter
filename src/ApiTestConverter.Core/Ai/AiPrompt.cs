using System.Text;

namespace ApiTestConverter.Core.Ai;

/// <summary>The text that is sent to the AI for one <see cref="AiTask"/>.</summary>
/// <param name="System">The rule files. The same for every task, so the provider can cache it.</param>
/// <param name="User">The scripts and the generated test, with secrets masked.</param>
public sealed record AiPrompt(string System, string User)
{
    /// <summary>The rule files, in the order they are sent.</summary>
    private static readonly string[] RuleFiles = ["general.md", "project.md", "scripts.md"];

    private static readonly Lazy<string> Instructions = new(ReadRuleFiles);

    /// <summary>Builds the prompt for <paramref name="task"/>.</summary>
    public static AiPrompt For(AiTask task, SecretMask secrets)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(secrets);

        var user = new StringBuilder();
        Section(user, "request_name", task.RequestName);
        Section(user, "pre_request_script", task.PreRequestScript);
        Section(user, "test_script", task.TestScript);
        Section(user, "generated_test", task.TestCode);
        Section(user, "schema_variables", string.Join("\n", (task.Schemas ?? new Dictionary<string, string>()).Select(s => $"{s.Key} = {s.Value}")));
        if (task.PreRequestScript is not null)
        {
            Section(user, "fixture_method", task.Shared?.Code);
        }

        return new AiPrompt(Instructions.Value, secrets.Apply(user.ToString()));
    }

    /// <summary>The prompt again, with the answer that did not work and what was wrong with it.</summary>
    public static AiPrompt Retry(AiTask task, SecretMask secrets, string previousAnswer, IEnumerable<string> problems)
    {
        ArgumentNullException.ThrowIfNull(secrets);

        var first = For(task, secrets);
        var user = new StringBuilder(first.User);
        Section(user, "previous_answer", previousAnswer);
        Section(user, "problems", string.Join("\n", problems.Select(problem => "- " + problem)));
        user.Append("The previous answer had the problems above. Give a complete new answer. Change only what the problems require.\n");

        return first with { User = secrets.Apply(user.ToString()) };
    }

    private static void Section(StringBuilder text, string tag, string? content)
    {
        if (!string.IsNullOrWhiteSpace(content))
        {
            text.Append('<').Append(tag).Append(">\n")
                .Append(content.ReplaceLineEndings("\n").Trim('\n'))
                .Append("\n</").Append(tag).Append(">\n");
        }
    }

    /// <summary>The files are embedded in the assembly, so the tool works wherever it is installed.</summary>
    private static string ReadRuleFiles() =>
        string.Join("\n", RuleFiles.Select(name =>
        {
            using var stream = typeof(AiPrompt).Assembly.GetManifestResourceStream("Ai.Instructions." + name)
                ?? throw new InvalidOperationException($"The rule file {name} is not embedded in the assembly.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().ReplaceLineEndings("\n");
        }));
}
