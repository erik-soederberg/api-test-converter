using ApiTestConverter.Core.Model;

namespace ApiTestConverter.Core.Generation;

/// <summary>
/// Writes the code that builds an <c>HttpRequestMessage</c> named "request": method, URL, body and headers.
/// Used both for the tests and for the token request in the fixture.
/// </summary>
internal static class RequestCode
{
    /// <summary>Headers that belong on the content, not on the request, in HttpClient.</summary>
    private static readonly string[] ContentHeaderNames = ["Allow", "Expires", "Last-Modified"];

    /// <summary>Writes the request.</summary>
    /// <param name="code">Where to write.</param>
    /// <param name="request">The request from the model.</param>
    /// <param name="resolve">Method that resolves {{variables}} at run time, for example "Resolve".</param>
    public static void Write(CodeWriter code, TestRequest request, string resolve)
    {
        code.Line(
            $"using var request = new HttpRequestMessage(new HttpMethod({CSharpCode.Literal(request.Method)}), " +
            $"{resolve}({CSharpCode.Literal(request.Url)}));");

        var hasContent = WriteBody(code, request, resolve);
        WriteHeaders(code, request, hasContent, resolve);
    }

    /// <summary>Writes the request body. Returns whether the request has content.</summary>
    private static bool WriteBody(CodeWriter code, TestRequest request, string resolve)
    {
        var body = request.Body;
        if (body is null)
        {
            return false;
        }

        switch (body.Kind)
        {
            case TestBodyKind.Raw:
                code.Line(
                    $"request.Content = new StringContent({resolve}({CSharpCode.Literal(body.Content ?? "")}), " +
                    "System.Text.Encoding.UTF8);");

                // Postman sets Content-Type from the body language unless a header says otherwise.
                var mediaType = MediaTypeFor(body.Language);
                if (mediaType is not null && !request.Headers.Any(h => IsHeader(h, "Content-Type")))
                {
                    WriteContentHeader(code, "Content-Type", CSharpCode.Literal(mediaType));
                }

                return true;

            case TestBodyKind.GraphQl:
                code.Line(
                    $"request.Content = new StringContent({resolve}({CSharpCode.Literal(body.Content ?? "")}), " +
                    "System.Text.Encoding.UTF8, \"application/json\");");
                return true;

            case TestBodyKind.UrlEncoded:
                code.Line("request.Content = new FormUrlEncodedContent(");
                code.Line("[");
                foreach (var field in body.Fields)
                {
                    code.Line(
                        $"    new KeyValuePair<string, string>({resolve}({CSharpCode.Literal(field.Name)}), " +
                        $"{resolve}({CSharpCode.Literal(field.Value)})),");
                }

                code.Line("]);");
                return true;

            case TestBodyKind.FormData:
                code.Line("var form = new MultipartFormDataContent();");
                foreach (var field in body.Fields)
                {
                    code.Line(
                        $"form.Add(new StringContent({resolve}({CSharpCode.Literal(field.Value)})), " +
                        $"{resolve}({CSharpCode.Literal(field.Name)}));");
                }

                code.Line("request.Content = form;");
                return true;

            default:
                code.Todo("The request body is of a kind that is not supported (for example a file upload).");
                return false;
        }
    }

    private static void WriteHeaders(CodeWriter code, TestRequest request, bool hasContent, string resolve)
    {
        foreach (var header in request.Headers)
        {
            var name = CSharpCode.Literal(header.Name);
            var value = $"{resolve}({CSharpCode.Literal(header.Value)})";

            if (IsHeader(header, "Content-Length"))
            {
                code.Line("// Content-Length is skipped: HttpClient sets it from the body.");
            }
            else if (!IsContentHeader(header.Name))
            {
                code.Line($"request.Headers.TryAddWithoutValidation({name}, {value});");
            }
            else if (hasContent)
            {
                WriteContentHeader(code, header.Name, value);
            }
            else
            {
                code.Line($"// {CSharpCode.SingleLine(header.Name)} is skipped: the request has no body.");
            }
        }
    }

    /// <summary>Replaces a content header, such as the Content-Type that StringContent sets by default.</summary>
    private static void WriteContentHeader(CodeWriter code, string name, string valueExpression)
    {
        var literal = CSharpCode.Literal(name);
        code.Line($"request.Content.Headers.Remove({literal});");
        code.Line($"request.Content.Headers.TryAddWithoutValidation({literal}, {valueExpression});");
    }

    private static string? MediaTypeFor(string? language) => language?.ToLowerInvariant() switch
    {
        "json" => "application/json",
        "xml" => "application/xml",
        "html" => "text/html",
        "javascript" => "application/javascript",
        "text" => "text/plain",
        _ => null,
    };

    private static bool IsHeader(TestHeader header, string name) =>
        string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase);

    private static bool IsContentHeader(string name) =>
        name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase)
        || ContentHeaderNames.Contains(name, StringComparer.OrdinalIgnoreCase);
}
