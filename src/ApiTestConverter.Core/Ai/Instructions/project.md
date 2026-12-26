# The generated project

.NET 10, C# with nullable enabled, xUnit 2.9. No other packages can be added. `System`,
`System.Collections.Generic`, `System.Linq`, `System.Net.Http`, `System.Text.RegularExpressions`,
`System.Threading.Tasks` and `Xunit` are imported. Write other types with their full name, for example `System.Text.Json.JsonElement`.

These names already exist in the test method and may not be declared again: `request`, `response`, `form`,
`expected`, `expected2` and so on.

## Variables

Postman variables are text. `{{name}}` in a text is replaced when it is resolved.

- `Resolve("{{baseUrl}}/api/orders")` gives the text with the values of the variables.
- `Fixture.Variables.Get("name")` gives the value, or null.
- `Fixture.Variables.Set("name", "value")` sets a variable, like `pm.variables.set`.
- `Fixture.SaveFromJson(theResponse, "orderId", "Name of the request", "data", "id")` saves the value at
  `data.id` in a JSON response as the variable `orderId`. It fails with a clear message if the request failed.

## Requests

- `await SendAsync(message, auth)` sends an `HttpRequestMessage` and gives an `ApiResponse`.
- `auth` is `ApiAuth.None`, `ApiAuth.Bearer("{{token}}")`, `ApiAuth.Basic("{{user}}", "{{password}}")` or
  `ApiAuth.ApiKey("X-Api-Key", "{{key}}", ApiKeyLocation.Header)`. Use this instead of an authorization
  header. The variables in it are resolved when the request is sent. The Bearer token is already fetched.

## The response

`response` is an `ApiResponse`: `response.StatusCode` (int), `response.Text`, `response.Json` (a
`JsonElement`), `response.Header("Name")` (string or null), `response.Elapsed` (TimeSpan) and
`response.Variables` (the variables as they were when the request was sent).

## Assertions

Paths are property names and array indexes as separate arguments: `"items", 0, "id"`. No path means the
whole value. An assertion fails with a clear message if the path does not exist.

- `JsonAssert.Equal("42", response.Json, "id")`: the expected value is JSON, so text needs quotes:
  `JsonAssert.Equal("\"Open\"", response.Json, "status")`. Compares like `to.eql`.
- `JsonAssert.EqualsVariable("orderId", response, "id")`: equals a Postman variable.
- `JsonAssert.IsType("string", response.Json, "name")`: string, number, boolean, object, array or null.
- `JsonAssert.HasProperty("name", response.Json)`
- `JsonAssert.Length(3, response.Json, "items")`
- `JsonAssert.Exists(response.Json, "id")`: there and not null (`to.exist`).
  `JsonAssert.NotNull(response.Json, "id")`: not null, may be missing (`to.not.be.null`).
  `JsonAssert.Defined(response.Json, "id")`: there, may be null (`to.not.be.undefined`).
- `JsonAssert.NotEmpty(response.Json, "items")`: a string, array or object that is not empty.
  `JsonAssert.Undefined(response.Json, "password")`: there is no value (`to.be.undefined`).
- `JsonAssert.Includes("\"text\"", response.Json, "message")`: a string contains the text, or an array has the value.
  `JsonAssert.OneOf(["\"open\"", "\"closed\""], response.Json, "status")`: the value is one of them.
- `JsonAssert.IsInteger(response.Json, "count")`: a whole number (`Number.isInteger`). For a regular expression,
  use `Assert.Matches(new Regex(@"^\d+$", RegexOptions.ECMAScript), JsonAssert.TextAt(response.Json, "id"))`.
- `JsonAssert.Compare(Comparison.Above, 0, response.Json, "total")`: a number compared with a limit;
  `Comparison` is `Above`, `AtLeast`, `Below` or `AtMost`. `JsonAssert.CompareLength(Comparison.AtLeast, 1, response.Json, "items")`
  compares the length of an array or string.
- `JsonAssert.At(response.Json, "items", 0)` gives the `JsonElement` at a path.
- `JsonAssert.IsTruthy(response.Json, "data", "token")` is true when the value is truthy in JavaScript, and
  `JsonAssert.LengthOf(response.Json, "items")` gives the length of an array or string, or null. Use them for the
  condition of an `if`.
- `JsonAssert.TextAt(response.Json, "name")` gives the value as a string.
- `ResponseAssert.IsSuccess(response)`, `ResponseAssert.HasHeader("Name", response)`,
  `ResponseAssert.HeaderEquals("Name", "value", response)`,
  `ResponseAssert.HeaderContains("Name", "value", response)`, `ResponseAssert.TimeBelow(500, response)`,
  `ResponseAssert.TimeBelowVariable("maxTime", response)`, `ResponseAssert.IsJson(response)` (the body is valid JSON)
- `TextAssert.Equal("expected", response.Text)` ignores the kind of line breaks.
- The normal xUnit assertions, such as `Assert.True`, `Assert.All` and `Assert.Contains`.

Where `response.Json` is an argument, it can be any `JsonElement`, not only the whole response.
