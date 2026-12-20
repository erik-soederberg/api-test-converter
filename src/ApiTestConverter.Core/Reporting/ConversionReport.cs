using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ApiTestConverter.Core.Reporting;

/// <summary>What converted a Postman check.</summary>
public enum ConvertedBy
{
    /// <summary>Nothing: it is left as TODO.</summary>
    Nothing,

    /// <summary>The rules.</summary>
    Rules,

    /// <summary>The AI. A person should review it.</summary>
    Ai,
}

/// <summary>A Postman check in the report.</summary>
/// <param name="Name">Name of the <c>pm.test</c>.</param>
/// <param name="ConvertedBy">What converted it.</param>
/// <param name="Reason">Why it is left as TODO; empty if it was converted.</param>
public sealed record CheckReport(string Name, ConvertedBy ConvertedBy, string Reason = "");

/// <summary>Something else than a check that is left as TODO, such as a pre-request script.</summary>
public sealed record TodoReport(string Part, string Reason);

/// <summary>What became of one request.</summary>
/// <param name="Folder">The Postman folder.</param>
/// <param name="Name">Name of the request.</param>
/// <param name="Checks">All checks that Postman runs for the request, also those from the folder and the collection.</param>
/// <param name="OtherTodos">Everything else that is left as TODO.</param>
/// <param name="Warnings">What a person should look at, even though it was converted.</param>
public sealed record RequestReport(
    string Folder,
    string Name,
    IReadOnlyList<CheckReport> Checks,
    IReadOnlyList<TodoReport> OtherTodos,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Number of checks that were converted by <paramref name="converter"/>.</summary>
    public int CountOf(ConvertedBy converter) => Checks.Count(check => check.ConvertedBy == converter);
}

/// <summary>
/// What was converted, by what, and what is left. The <c>analyze</c> and <c>convert</c> commands take
/// all their numbers from here, so they always agree.
/// </summary>
/// <remarks>Holds names and reasons, but never code from the scripts.</remarks>
/// <param name="SuiteName">Name of the collection.</param>
/// <param name="Requests">One entry per request, in Postman order.</param>
/// <param name="Warnings">What a person should look at that concerns the whole collection.</param>
public sealed partial record ConversionReport(
    string SuiteName,
    IReadOnlyList<RequestReport> Requests,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Name of the report file in a generated project.</summary>
    public const string FileName = "conversion-report.md";

    /// <summary>Number of checks that were converted by <paramref name="converter"/>.</summary>
    public int CountOf(ConvertedBy converter) => Requests.Sum(request => request.CountOf(converter));

    /// <summary>The report as Markdown tables, with aligned columns so it can be read as plain text too.</summary>
    public string ToMarkdown()
    {
        var text = new StringBuilder();
        var rules = CountOf(ConvertedBy.Rules);
        var ai = CountOf(ConvertedBy.Ai);
        var left = CountOf(ConvertedBy.Nothing);
        var total = rules + ai + left;

        text.Append($"# Conversion report: {Escape(SuiteName)}\n\n");
        Table(text, ["Postman checks", "Count", "Share"],
        [
            ["Converted by rules", Number(rules), Share(rules, total)],
            ["Converted by AI", Number(ai), Share(ai, total)],
            ["Left as TODO", Number(left), Share(left, total)],
            ["Total", Number(total), Share(total, total)],
        ]);

        text.Append("\n## Requests\n\n");
        Table(text, ["Folder", "Request", "Rules", "AI", "TODO", "Other TODOs"],
        [
            .. Requests.Select(request => Row(
                request.Folder,
                request.Name,
                Number(request.CountOf(ConvertedBy.Rules)),
                Number(request.CountOf(ConvertedBy.Ai)),
                Number(request.CountOf(ConvertedBy.Nothing)),
                Number(request.OtherTodos.Count))),
            ["Total", "", Number(rules), Number(ai), Number(left), Number(Requests.Sum(request => request.OtherTodos.Count))],
        ]);

        Section(text, "Left as TODO", ["Folder", "Request", "Part", "Why"], Requests.SelectMany(request =>
            request.OtherTodos.Select(todo => Row(request.Folder, request.Name, todo.Part, todo.Reason))
                .Concat(request.Checks
                    .Where(check => check.ConvertedBy == ConvertedBy.Nothing)
                    .Select(check => Row(request.Folder, request.Name, $"Check: {check.Name}", check.Reason)))));

        Section(text, "To look at", ["Folder", "Request", "What"], Warnings.Select(warning => Row("(all)", "(all)", warning))
            .Concat(Requests.SelectMany(request => request.Warnings.Select(warning => Row(request.Folder, request.Name, warning)))));

        Section(text, "Converted checks", ["Folder", "Request", "Check", "Converted by"], Requests.SelectMany(request =>
            request.Checks
                .Where(check => check.ConvertedBy != ConvertedBy.Nothing)
                .Select(check => Row(request.Folder, request.Name, check.Name, check.ConvertedBy == ConvertedBy.Ai ? "AI" : "Rules"))));

        return text.ToString();
    }

    private static string[] Row(params string[] cells) => cells;

    /// <summary>A heading with a table. Left out if there are no rows.</summary>
    private static void Section(StringBuilder text, string heading, string[] header, IEnumerable<string[]> rows)
    {
        var list = rows.ToList();
        if (list.Count > 0)
        {
            text.Append($"\n## {heading}\n\n");
            Table(text, header, list);
        }
    }

    private static void Table(StringBuilder text, string[] header, IReadOnlyList<string[]> rows)
    {
        var lines = rows.Prepend(header).Select(row => row.Select(Escape).ToArray()).ToList();
        var widths = header.Select((_, column) => Math.Max(3, lines.Max(line => line[column].Length))).ToArray();

        for (var i = 0; i < lines.Count; i++)
        {
            text.Append("| ").AppendJoin(" | ", lines[i].Select((cell, column) => cell.PadRight(widths[column]))).Append(" |\n");
            if (i == 0)
            {
                text.Append("| ").AppendJoin(" | ", widths.Select(width => new string('-', width))).Append(" |\n");
            }
        }
    }

    /// <summary>Text from the collection on one line, without characters that would break the table or become formatting.</summary>
    private static string Escape(string text) => Special().Replace(WhiteSpace().Replace(text, " ").Trim(), @"\$0");

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Share(int value, int total) =>
        total == 0 ? "-" : Number((int)Math.Round(100.0 * value / total, MidpointRounding.AwayFromZero)) + " %";

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    [GeneratedRegex(@"[\\|`*<\[\]]")]
    private static partial Regex Special();
}
