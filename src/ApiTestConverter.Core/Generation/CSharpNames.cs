using System.Text;

namespace ApiTestConverter.Core.Generation;

/// <summary>Turns names from the source, such as folder and request names, into valid C# identifiers.</summary>
/// <remarks>
/// Every generated name starts with an upper-case letter or "_", so it can never be a C# keyword:
/// all keywords are lower case.
/// </remarks>
public static class CSharpNames
{
    /// <summary>
    /// Project name in PascalCase, for example "ApiTestConverter Demo - Tickets" becomes "ApiTestConverterDemoTickets".
    /// </summary>
    public static string ProjectName(string suiteName) => PascalCase(suiteName, "Generated");

    /// <summary>
    /// Text in PascalCase with only letters and digits, for example "Demo - Local" becomes "DemoLocal".
    /// Returns <paramref name="fallback"/> if the text has no letters or digits.
    /// </summary>
    public static string PascalCase(string text, string fallback)
    {
        var name = string.Concat(Words(text).Select(Capitalize));
        return name.Length == 0 ? fallback : StartWithLetter(name);
    }

    /// <summary>
    /// Test class name for a group, for example "Tickets" becomes "TicketsTests".
    /// Nested folders are joined with "_": "Users/Admin api" becomes "Users_AdminApiTests".
    /// </summary>
    public static string ClassName(string groupName)
    {
        var segments = groupName
            .Split('/')
            .Select(segment => string.Concat(Words(segment).Select(Capitalize)))
            .Where(segment => segment.Length > 0)
            .ToList();

        var name = segments.Count == 0 ? "Group" : string.Join("_", segments);
        return StartWithLetter(name) + "Tests";
    }

    /// <summary>
    /// Test method name in sentence style, for example "Get ticket by id" becomes "Get_ticket_by_id".
    /// </summary>
    public static string MethodName(string requestName)
    {
        var words = Words(requestName).ToList();
        if (words.Count == 0)
        {
            return "Request";
        }

        words[0] = Capitalize(words[0]);
        return StartWithLetter(string.Join("_", words));
    }

    /// <summary>
    /// Returns <paramref name="name"/>, or the name with "_2", "_3" and so on if it is already taken,
    /// and adds the result to <paramref name="taken"/>.
    /// </summary>
    public static string Unique(string name, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);

        var candidate = name;
        var number = 2;
        while (!taken.Add(candidate))
        {
            candidate = $"{name}_{number}";
            number++;
        }

        return candidate;
    }

    /// <summary>Splits a name into words of letters and digits. Everything else separates words.</summary>
    private static IEnumerable<string> Words(string text)
    {
        // Form C joins a letter and a combining accent (a + U+030A -> å), so they stay in one word.
        var normalized = text.Normalize(NormalizationForm.FormC);
        var word = new StringBuilder();

        foreach (var c in normalized)
        {
            if (char.IsLetterOrDigit(c))
            {
                word.Append(c);
            }
            else if (word.Length > 0)
            {
                yield return word.ToString();
                word.Clear();
            }
        }

        if (word.Length > 0)
        {
            yield return word.ToString();
        }
    }

    private static string Capitalize(string word) =>
        char.ToUpperInvariant(word[0]) + word[1..];

    /// <summary>An identifier cannot start with a digit.</summary>
    internal static string StartWithLetter(string name) =>
        char.IsDigit(name[0]) ? "_" + name : name;
}
